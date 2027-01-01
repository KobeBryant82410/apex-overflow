"""Generate original high-resolution office lobby textures (PIL, no external assets).

Outputs into release/godot/assets/models/hongkong/routes/office_lobby_tex/:
  - stone_granite.png, stone_granite_n.png  (seamless speckled granite albedo + normal map)
  - lobby_interior_0/1/2.png               (2400x960 double-height perspective lobby murals)
"""
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
OUT_DIR = os.path.join(ROOT, "release", "godot", "assets", "models", "hongkong", "routes", "office_lobby_tex")


def make_granite():
    rng = np.random.default_rng(20260101)
    n = 1024
    # Fine crystalline speckle via multi-scale noise
    base = rng.normal(0, 1, (n, n))
    from scipy.ndimage import gaussian_filter
    fine = gaussian_filter(base, 0.55) * 1.4
    mid = gaussian_filter(rng.normal(0, 1, (n, n)), 2.2) * 2.0
    coarse = gaussian_filter(rng.normal(0, 1, (n, n)), 14.0) * 3.0
    speck = rng.normal(0, 1, (n, n))
    quartz = np.clip(speck - 1.7, 0, 3) * 26.0
    mica = -np.clip(-speck - 2.1, 0, 4) * 32.0
    grain = 11.0 * fine + 6.5 * mid + 4.0 * coarse + quartz * 1.25 + mica * 1.2

    r = np.clip(198 + grain * 1.05 + 3.0, 0, 255)
    g = np.clip(190 + grain * 1.0 + 1.0, 0, 255)
    b = np.clip(178 + grain * 0.92, 0, 255)
    rgb = np.stack([r, g, b], -1)

    # Subtle stone slab joints: 2 x 2 slabs per tile with tiny chamfer bevel
    height = grain * 0.06
    for pos in (0, 512):
        d = np.minimum(np.abs(np.arange(n) - pos), n - np.abs(np.arange(n) - pos))
        groove = np.exp(-(d[:, None] ** 2) / 2.2) * 18.0 + np.exp(-(np.minimum(d, 6)[:, None] - 3.0) ** 2 / 3.0) * 3.0
        rgb[:, :, 0] -= groove
        rgb[:, :, 1] -= groove
        rgb[:, :, 2] -= groove
        height -= groove * 0.12
        height_row = np.exp(-(d ** 2) / 2.2) * 18.0
        height -= height_row[None, :] * 0.0  # symmetric handled below
    # Recompute height cleanly including vertical joints
    height = grain * 0.05
    axis = np.arange(n)
    for axis_dim in (0, 1):
        for pos in (0, 512):
            d = np.minimum(np.abs(axis - pos), n - np.abs(axis - pos)).astype(float)
            prof = -np.exp(-(d ** 2) / 1.8) * 2.2 + np.exp(-((d - 3.0) ** 2) / 3.0) * 0.5
            shape = (1, n) if axis_dim == 0 else (n, 1)
            height += prof.reshape(shape)

    # Slight warm patch variation
    patch = gaussian_filter(rng.normal(0, 1, (n, n)), 48.0)
    patch = patch / (np.abs(patch).max() + 1e-6) * 6.0
    rgb[:, :, 0] += patch
    rgb[:, :, 1] += patch * 0.85
    rgb[:, :, 2] += patch * 0.6
    albedo = Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8), "RGB")
    albedo.save(os.path.join(OUT_DIR, "stone_granite.png"))

    # Wrap-around normal map from height
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.55
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.55
    nx, ny, nz = -dx, -dy, np.ones_like(dx)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    nmap = np.stack([(nx / ln) * 0.5 + 0.5, (ny / ln) * 0.5 + 0.5, (nz / ln) * 0.5 + 0.5], -1)
    Image.fromarray((nmap * 255).astype(np.uint8), "RGB").save(os.path.join(OUT_DIR, "stone_granite_n.png"))


class Painter:
    """1-point perspective helper mapping 3D room coords to 2D canvas.

    Room coords: X in [-half_w, +half_w], Y in [0, room_h] up, Z in [0, room_d] away from viewer.
    """
    def __init__(self, w, h, vp_x, vp_y, f):
        self.w, self.h = w, h
        self.vx, self.vy = vp_x, vp_y
        self.f = f  # pixels per metre at Z=1 reference plane scale
        # camera sits at Z = z_cam (negative -> inside viewer side), Y = eye_y
        self.z_cam = 0.0
        self.eye_y = 1.62

    def proj(self, x, y, z):
        zz = max(z - self.z_cam, 0.35)
        return (self.vx + x * self.f / zz, self.vy - (y - self.eye_y) * self.f / zz)


def quad_dr(dr, pts, fill):
    dr.polygon([(float(p[0]), float(p[1])) for p in pts], fill=fill)


def make_interior(idx, stone_rgb, dark_rgb, metal_rgb, wood_rgb, light_rgb, seed):
    W, H = 2400, 960
    rng = np.random.default_rng(seed)
    # Camera room model: eye at Z=0, VP at canvas center-ish
    f = 760.0
    P = Painter(W, H, W * 0.5, H * 0.505, f)
    P.z_cam = 0.0
    P.eye_y = 1.65

    # Room extends Z from z_front=3.4 (nearest visible edges) to z_back=15.5
    z_near, z_far = 3.4, 15.8
    half_w, room_h = 7.6, 9.4

    # Base background fill (back wall base)
    img = Image.new("RGB", (W, H), tuple(int(c * 0.72) for c in stone_rgb))
    glow = np.zeros((H, W, 3), dtype=np.float32)

    def add_glow_dot(x, y, r, color, strength=1.0):
        x0, x1 = max(0, int(x - r * 3)), min(W, int(x + r * 3))
        y0, y1 = max(0, int(y - r * 3)), min(H, int(y + r * 3))
        if x1 <= x0 or y1 <= y0:
            return
        yy, xx = np.mgrid[y0:y1, x0:x1]
        d2 = ((xx - x) ** 2 + (yy - y) ** 2) / max(r * r, 1.0)
        g = np.exp(-d2 * 0.9)[..., None] * np.array(color, dtype=np.float32)[None, None, :] * strength
        glow[y0:y1, x0:x1] += g

    dr = ImageDraw.Draw(img)

    # --- Ceiling plane (Y = room_h) ---
    c_tl, c_tr = P.proj(-half_w, room_h, z_near), P.proj(half_w, room_h, z_near)
    c_fl, c_fr = P.proj(-half_w, room_h, z_far), P.proj(half_w, room_h, z_far)
    quad_dr(dr, [c_tl, c_tr, c_fr, c_fl], tuple(int(c * 0.82) for c in stone_rgb))

    # Ceiling coffers in perspective (3 columns x 6 bays)
    for zi in range(6):
        za = z_near + (z_far - z_near) * (zi / 6.0) ** 1.15
        zb = z_near + (z_far - z_near) * ((zi + 1) / 6.0) ** 1.15
        for xi in range(3):
            xa = -half_w * 0.92 + (2 * half_w * 0.92) * xi / 3.0 + 0.28
            xb = -half_w * 0.92 + (2 * half_w * 0.92) * (xi + 1) / 3.0 - 0.28
            pts = [P.proj(xa, room_h, za + 0.25), P.proj(xb, room_h, za + 0.25),
                   P.proj(xb, room_h, zb - 0.25), P.proj(xa, room_h, zb - 0.25)]
            col = tuple(int(c * (0.68 if (xi == 1) else 0.76)) for c in stone_rgb)
            quad_dr(dr, pts, col)
            # recessed perimeter cove light inside each coffer
            inner = [P.proj(xa + 0.16, room_h - 0.03, za + 0.42), P.proj(xb - 0.16, room_h - 0.03, za + 0.42),
                     P.proj(xb - 0.16, room_h - 0.03, zb - 0.42), P.proj(xa + 0.16, room_h - 0.03, zb - 0.42)]
            dr.line([inner[0], inner[1]], fill=light_rgb, width=3)
            dr.line([inner[3], inner[2]], fill=tuple(int(c * 0.85) for c in light_rgb), width=2)
            p1, p2 = P.proj(xa, room_h, za), P.proj(xb, room_h, za)
            add_glow_dot((p1[0] + p2[0]) / 2, (p1[1] + p2[1]) / 2, 45, light_rgb, 0.28)

    # --- Floor (Y = 0) polished marble with perspective tiles + reflections ---
    f_tl, f_tr = P.proj(-half_w, 0, z_near), P.proj(half_w, 0, z_near)
    f_fl, f_fr = P.proj(-half_w, 0, z_far), P.proj(half_w, 0, z_far)
    floor_base = tuple(int(c * 0.80) for c in stone_rgb)
    quad_dr(dr, [f_tl, f_tr, f_fr, f_fl], floor_base)
    # subtle vertical luminance gradient on floor
    fl_arr = np.array(img, dtype=np.float32)
    yy = np.arange(H, dtype=np.float32)[:, None]
    fy0 = min(f_fl[1], H - 1)
    mask_floor = (yy >= fy0).astype(np.float32)
    grad = np.clip((yy - fy0) / max(H - fy0, 1), 0, 1)
    fl_arr += (grad * 14.0)[..., None] * mask_floor[..., None]
    img = Image.fromarray(np.clip(fl_arr, 0, 255).astype(np.uint8), "RGB")
    dr = ImageDraw.Draw(img)

    grout = tuple(int(c * 0.60) for c in stone_rgb)
    for gx in np.arange(-half_w, half_w + 0.01, 1.6):
        a, b = P.proj(gx, 0, z_near), P.proj(gx, 0, z_far)
        dr.line([a, b], fill=grout, width=2)
    # transverse joints spaced evenly in world Z (perspective compressed naturally!)
    zt = z_near
    while zt < z_far:
        a, b = P.proj(-half_w, 0, zt), P.proj(half_w, 0, zt)
        dr.line([a, b], fill=grout, width=2 if zt < 9 else 1)
        zt += 1.6

    # --- Side walls (X = +-half_w) with pilasters and elevator portals ---
    for side in (-1, 1):
        wall_x = side * half_w
        p1, p2 = P.proj(wall_x, 0, z_near), P.proj(wall_x, room_h, z_near)
        p3, p4 = P.proj(wall_x, room_h, z_far), P.proj(wall_x, 0, z_far)
        wall_col = tuple(int(c * (0.86 if side < 0 else 0.80)) for c in stone_rgb)
        quad_dr(dr, [p1, p2, p3, p4], wall_col)
        # stone panel vertical joints along wall
        for k in range(16):
            zz = z_near + k * (z_far - z_near) / 16.0
            a, b = P.proj(wall_x - side * 0.01, 0.05, zz), P.proj(wall_x - side * 0.01, room_h - 0.05, zz)
            dr.line([a, b], fill=tuple(int(c * 0.70) for c in stone_rgb), width=1)
        # horizontal stone courses + mezzanine balcony slab at Y=4.6
        for yy_m in (1.2, 2.4, 3.6, 4.55, 6.2, 7.8):
            a, b = P.proj(wall_x - side * 0.01, yy_m, z_near), P.proj(wall_x - side * 0.01, yy_m, z_far)
            dr.line([a, b], fill=tuple(int(c * 0.66) for c in stone_rgb), width=2)

        # Mezzanine gallery soffit + glass balustrade + brass handrail along side walls
        mz_y = 4.65
        mz_in = wall_x - side * 0.85
        quad_dr(dr, [P.proj(wall_x, mz_y, z_near), P.proj(mz_in, mz_y, z_near),
                     P.proj(mz_in, mz_y, z_far), P.proj(wall_x, mz_y, z_far)], tuple(int(c * 0.62) for c in dark_rgb))
        # soffit warm LED strip
        la, lb = P.proj(mz_in, mz_y - 0.04, z_near), P.proj(mz_in, mz_y - 0.04, z_far)
        dr.line([la, lb], fill=light_rgb, width=4)
        add_glow_dot(la[0], la[1], 55, light_rgb, 0.22)
        # balustrade glass + handrail
        rail_top, rail_bot = 5.72, mz_y + 0.08
        quad_dr(dr, [P.proj(mz_in, rail_bot, z_near), P.proj(mz_in, rail_top, z_near),
                     P.proj(mz_in, rail_top, z_far), P.proj(mz_in, rail_bot, z_far)],
                tuple(int(c * 0.95 + 30) for c in metal_rgb))
        ha, hb = P.proj(mz_in, rail_top, z_near), P.proj(mz_in, rail_top, z_far)
        dr.line([ha, hb], fill=metal_rgb, width=5)
        for k in range(22):
            zz = z_near + (z_far - z_near) * k / 21.0
            a, b = P.proj(mz_in, rail_bot, zz), P.proj(mz_in, rail_top, zz)
            dr.line([a, b], fill=metal_rgb, width=2)

        # 3 elevator portals in perspective along each side wall below mezzanine
        for ez in (6.2, 9.2, 12.2):
            ew = 2.5  # along Z
            eh = 3.25
            z0, z1 = ez - ew / 2, ez + ew / 2
            xface = wall_x - side * 0.06
            # dark bronze portal frame outer
            quad_dr(dr, [P.proj(xface, 0, z0), P.proj(xface, eh + 0.35, z0),
                         P.proj(xface, eh + 0.35, z1), P.proj(xface, 0, z1)], dark_rgb)
            # stone/bronze architrave highlight edge
            fr = tuple(min(255, int(c * 1.15)) for c in metal_rgb)
            a, b = P.proj(xface - side * 0.01, eh + 0.35, z0), P.proj(xface - side * 0.01, eh + 0.35, z1)
            dr.line([a, b], fill=fr, width=4)
            # inner elevator doors (two brushed metal leaves with center seam)
            ix0, ix1 = z0 + 0.28, z1 - 0.28
            quad_dr(dr, [P.proj(xface - side * 0.02, 0, ix0), P.proj(xface - side * 0.02, eh, ix0),
                         P.proj(xface - side * 0.02, eh, ix1), P.proj(xface - side * 0.02, 0, ix1)],
                    tuple(int(c * 0.88) for c in metal_rgb))
            # door brushed vertical sheen bands
            for bnd in np.linspace(ix0, ix1, 9):
                a, b = P.proj(xface - side * 0.03, 0, bnd), P.proj(xface - side * 0.03, eh, bnd)
                dr.line([a, b], fill=tuple(min(255, int(c * 1.12)) for c in metal_rgb), width=2)
            se_a, se_b = P.proj(xface - side * 0.04, 0, (ix0 + ix1) / 2), P.proj(xface - side * 0.04, eh, (ix0 + ix1) / 2)
            dr.line([se_a, se_b], fill=tuple(int(c * 0.42) for c in dark_rgb), width=2)
            # floor indicator lightbox above door
            ind = [P.proj(xface - side * 0.05, eh + 0.10, z0 + 0.85), P.proj(xface - side * 0.05, eh + 0.26, z0 + 0.85),
                   P.proj(xface - side * 0.05, eh + 0.26, z1 - 0.85), P.proj(xface - side * 0.05, eh + 0.10, z1 - 0.85)]
            quad_dr(dr, ind, light_rgb)
            mp = P.proj(xface, eh + 0.18, ez)
            add_glow_dot(mp[0], mp[1], 26, light_rgb, 0.55)

        # Fluted stone pilasters between elevator bays on side walls
        for pz in (4.55, 7.7, 10.7, 13.7, 15.4):
            pw = 0.85
            z0, z1 = pz - pw / 2, pz + pw / 2
            # projecting pier face (x protrudes inward by 0.38m)
            px = wall_x - side * 0.38
            quad_dr(dr, [P.proj(px, 0, z0), P.proj(px, mz_y, z0), P.proj(px, mz_y, z1), P.proj(px, 0, z1)],
                    tuple(min(255, int(c * 1.02)) for c in stone_rgb))
            quad_dr(dr, [P.proj(wall_x, 0, z0 if side < 0 else z1), P.proj(wall_x, mz_y, z0 if side < 0 else z1),
                         P.proj(px, mz_y, z1), P.proj(px, 0, z1)], tuple(int(c * 0.70) for c in stone_rgb))
            for k in range(5):
                zz = z0 + 0.12 + (pw - 0.24) * k / 4.0
                a, b = P.proj(px - side * 0.01, 0.1, zz), P.proj(px - side * 0.01, mz_y - 0.1, zz)
                dr.line([a, b], fill=tuple(int(c * 0.74) for c in stone_rgb), width=2)

    # --- Back wall (Z = z_far): double-height feature stone wall + mezzanine bridge ---
    b_tl, b_tr = P.proj(-half_w, room_h, z_far), P.proj(half_w, room_h, z_far)
    b_bl, b_br = P.proj(-half_w, 0, z_far), P.proj(half_w, 0, z_far)
    quad_dr(dr, [b_tl, b_tr, b_br, b_bl], tuple(int(c * 0.93) for c in stone_rgb))
    # vertical feature fins on back wall above and beside reception
    for fx in np.linspace(-half_w + 0.3, half_w - 0.3, 46):
        a, b = P.proj(fx, 0.1, z_far - 0.06), P.proj(fx, room_h - 0.1, z_far - 0.06)
        col = tuple(int(c * (0.80 if int(abs(fx) * 10) % 2 == 0 else 1.03)) for c in stone_rgb)
        dr.line([a, b], fill=col, width=3)
    # warm wall wash gradient on back wall center
    b_arr = np.array(img, dtype=np.float32)
    yv, xv = np.mgrid[0:H, 0:W]
    wx = np.exp(-((xv - W * 0.5) / 420.0) ** 2)
    wy = np.exp(-((yv - H * 0.48) / 260.0) ** 2)
    b_arr += (wx * wy)[..., None] * np.array(light_rgb, dtype=np.float32)[None, None, :] * 0.10
    img = Image.fromarray(np.clip(b_arr, 0, 255).astype(np.uint8), "RGB")
    dr = ImageDraw.Draw(img)

    # Mezzanine bridge across back wall at Y=4.65
    mz_y = 4.65
    quad_dr(dr, [P.proj(-half_w, mz_y - 0.32, z_far - 0.7), P.proj(half_w, mz_y - 0.32, z_far - 0.7),
                 P.proj(half_w, mz_y, z_far - 0.7), P.proj(-half_w, mz_y, z_far - 0.7)], dark_rgb)
    # glowing cove line under mezzanine bridge
    ma, mb = P.proj(-half_w + 0.3, mz_y - 0.34, z_far - 0.72), P.proj(half_w - 0.3, mz_y - 0.34, z_far - 0.72)
    dr.line([ma, mb], fill=light_rgb, width=5)
    add_glow_dot((ma[0] + mb[0]) / 2, ma[1], 110, light_rgb, 0.30)
    # glass balustrade across back mezzanine + handrail
    quad_dr(dr, [P.proj(-half_w, mz_y, z_far - 0.72), P.proj(half_w, mz_y, z_far - 0.72),
                 P.proj(half_w, mz_y + 1.05, z_far - 0.72), P.proj(-half_w, mz_y + 1.05, z_far - 0.72)],
            tuple(int(c * 0.85 + 35) for c in metal_rgb))
    ha, hb = P.proj(-half_w, mz_y + 1.05, z_far - 0.74), P.proj(half_w, mz_y + 1.05, z_far - 0.74)
    dr.line([ha, hb], fill=metal_rgb, width=4)
    # elevator portals on back wall upper mezzanine level (3 doors)
    for bx in (-3.6, 0.0, 3.6):
        quad_dr(dr, [P.proj(bx - 1.12, mz_y, z_far - 0.79), P.proj(bx + 1.12, mz_y, z_far - 0.79),
                     P.proj(bx + 1.12, mz_y + 2.72, z_far - 0.79), P.proj(bx - 1.12, mz_y + 2.72, z_far - 0.79)], dark_rgb)
        quad_dr(dr, [P.proj(bx - 0.95, mz_y, z_far - 0.8), P.proj(bx + 0.95, mz_y, z_far - 0.8),
                     P.proj(bx + 0.95, mz_y + 2.5, z_far - 0.8), P.proj(bx - 0.95, mz_y + 2.5, z_far - 0.8)], metal_rgb)
        ip0, ip1 = P.proj(bx - 0.4, mz_y + 2.56, z_far - 0.82), P.proj(bx + 0.4, mz_y + 2.68, z_far - 0.82)
        dr.rectangle([ip0[0], ip1[1], ip1[0], ip0[1]], fill=light_rgb)
        a, b = P.proj(bx, mz_y, z_far - 0.82), P.proj(bx, mz_y + 2.5, z_far - 0.82)
        dr.line([a, b], fill=dark_rgb, width=2)

    # Backlit circular brand emblem on feature wall above reception (Y ~ 3.1)
    em_c = P.proj(0, 2.95, z_far - 0.12)
    em_r = int(0.95 * f / (z_far - 0.12))
    dr.ellipse([em_c[0] - em_r, em_c[1] - em_r, em_c[0] + em_r, em_c[1] + em_r],
               outline=light_rgb, width=8)
    dr.ellipse([em_c[0] - em_r * 0.68, em_c[1] - em_r * 0.68, em_c[0] + em_r * 0.68, em_c[1] + em_r * 0.68],
               outline=tuple(int(c * 0.95) for c in light_rgb), width=3)
    add_glow_dot(em_c[0], em_c[1], em_r * 0.85, light_rgb, 0.35)

    # Tall indoor planters with lush trees flanking reception at Z ~ 13.5
    def draw_plant_tree(px, pz, scale=1.0):
        base_y = 0.0
        # pot shadow on floor
        sc = P.proj(px, 0, pz)
        pw = int(0.62 * scale * f / pz)
        dr.ellipse([sc[0] - pw * 1.4, sc[1] - pw * 0.25, sc[0] + pw * 1.4, sc[1] + pw * 0.25], fill=tuple(int(c * 0.52) for c in stone_rgb))
        # tapered bronze planter pot (0.78m tall)
        q0 = P.proj(px - 0.42 * scale, base_y, pz + 0.35)
        q1 = P.proj(px + 0.42 * scale, base_y, pz + 0.35)
        q2 = P.proj(px + 0.48 * scale, 0.78 * scale, pz + 0.35)
        q3 = P.proj(px - 0.48 * scale, 0.78 * scale, pz + 0.35)
        quad_dr(dr, [q0, q1, q2, q3], dark_rgb)
        # trunk
        t0, t1 = P.proj(px, 0.7 * scale, pz), P.proj(px, 2.5 * scale, pz)
        dr.line([t0, t1], fill=(58, 42, 28), width=max(3, int(0.09 * f / pz)))
        # foliage clusters (layered soft ellipses)
        greens = [(34, 62, 38), (46, 82, 46), (62, 104, 56), (82, 122, 66)]
        cxp, cyp = P.proj(px, 2.65 * scale, pz)
        rr = 0.95 * scale * f / pz
        for k in range(38):
            ang = rng.uniform(0, math.tau)
            rad = rng.uniform(0, rr * 0.78)
            ox, oy = math.cos(ang) * rad, math.sin(ang) * rad * 0.95
            er = rng.uniform(0.22, 0.42) * rr
            col = greens[k % len(greens)]
            dr.ellipse([cxp + ox - er, cyp + oy - er * 0.9, cxp + ox + er, cyp + oy + er * 0.9], fill=col)

    draw_plant_tree(-5.4, 13.4, 1.05)
    draw_plant_tree(5.4, 13.4, 1.05)
    draw_plant_tree(-6.3, 9.8, 0.95)
    draw_plant_tree(6.3, 9.8, 0.95)

    # Lounge seating clusters (sofas + coffee tables + warm floor lamps) in mid-ground
    def draw_sofa(sx, sz, width=2.3, facing=1):
        # sofa depth 0.95m along Z, facing corridor
        z0, z1 = sz - 0.48, sz + 0.48
        x0, x1 = sx - width / 2, sx + width / 2
        # soft floor shadow
        c0, c1 = P.proj(x0, 0, z1), P.proj(x1, 0, z0)
        dr.ellipse([min(c0[0], c1[0]) - 8, P.proj(sx, 0, sz)[1] - 10, max(c0[0], c1[0]) + 8, P.proj(sx, 0, z0)[1] + 10],
                   fill=tuple(int(c * 0.58) for c in stone_rgb))
        leather = wood_rgb if idx != 2 else (122, 86, 58)
        leather_hi = tuple(min(255, int(c * 1.25)) for c in leather)
        leather_lo = tuple(int(c * 0.68) for c in leather)
        # seat base front face
        quad_dr(dr, [P.proj(x0, 0.08, z0), P.proj(x1, 0.08, z0), P.proj(x1, 0.42, z0), P.proj(x0, 0.42, z0)], leather_lo)
        # seat cushion top
        quad_dr(dr, [P.proj(x0, 0.42, z0), P.proj(x1, 0.42, z0), P.proj(x1, 0.42, z1), P.proj(x0, 0.42, z1)], leather)
        # backrest
        bz0, bz1 = (z1 - 0.22, z1) if facing > 0 else (z0, z0 + 0.22)
        quad_dr(dr, [P.proj(x0, 0.42, bz0), P.proj(x1, 0.42, bz0), P.proj(x1, 0.92, bz0), P.proj(x0, 0.92, bz0)], leather)
        quad_dr(dr, [P.proj(x0, 0.92, bz0), P.proj(x1, 0.92, bz0), P.proj(x1, 0.92, bz1), P.proj(x0, 0.92, bz1)], leather_hi)
        # cushions seam lines
        for frac in (0.25, 0.5, 0.75):
            xx = x0 + width * frac
            a, b = P.proj(xx, 0.43, z0 + 0.05), P.proj(xx, 0.43, bz0)
            dr.line([a, b], fill=leather_lo, width=2)
        # armrests
        for ax in (x0, x1 - 0.18):
            quad_dr(dr, [P.proj(ax, 0.42, z0), P.proj(ax + 0.18, 0.42, z0), P.proj(ax + 0.18, 0.64, z0), P.proj(ax, 0.64, z0)], leather)
            quad_dr(dr, [P.proj(ax, 0.64, z0), P.proj(ax + 0.18, 0.64, z0), P.proj(ax + 0.18, 0.64, z1), P.proj(ax, 0.64, z1)], leather_hi)

    draw_sofa(-5.05, 7.4, width=2.5, facing=1)
    draw_sofa(5.05, 7.4, width=2.5, facing=-1)
    draw_sofa(-5.15, 10.9, width=2.3, facing=1)
    draw_sofa(5.15, 10.9, width=2.3, facing=-1)
    # low marble coffee tables + glowing table lamps between sofas
    for tx, tz in ((-5.05, 8.55), (5.05, 8.55)):
        x0, x1 = tx - 0.65, tx + 0.65
        quad_dr(dr, [P.proj(x0, 0, tz), P.proj(x1, 0, tz), P.proj(x1, 0.36, tz), P.proj(x0, 0.36, tz)], dark_rgb)
        quad_dr(dr, [P.proj(x0, 0.36, tz - 0.38), P.proj(x1, 0.36, tz - 0.38), P.proj(x1, 0.36, tz + 0.38), P.proj(x0, 0.36, tz + 0.38)], stone_rgb)

    # Main monolithic stone reception desk in foreground-mid at Z=7.2 (backs onto corridor center-left offset)
    # Place slightly off-axis? Keep centered grand concierge counter with brass reveals
    dx0, dx1, dz0, dz1, dh = -3.3, 3.3, 6.7, 7.55, 1.12
    # desk floor shadow
    sh = [P.proj(dx0 - 0.25, 0, dz0 - 0.25), P.proj(dx1 + 0.25, 0, dz0 - 0.25),
          P.proj(dx1 + 0.25, 0, dz1 + 0.2), P.proj(dx0 - 0.25, 0, dz1 + 0.2)]
    quad_dr(dr, sh, tuple(int(c * 0.56) for c in stone_rgb))
    # front stone panel of desk (fluted vertical fins)
    quad_dr(dr, [P.proj(dx0, 0.06, dz0), P.proj(dx1, 0.06, dz0), P.proj(dx1, dh - 0.08, dz0), P.proj(dx0, dh - 0.08, dz0)],
            tuple(int(c * 0.90) for c in stone_rgb))
    for fx in np.linspace(dx0 + 0.08, dx1 - 0.08, 56):
        a, b = P.proj(fx, 0.08, dz0 - 0.02), P.proj(fx, dh - 0.10, dz0 - 0.02)
        dr.line([a, b], fill=tuple(int(c * 0.76) for c in stone_rgb), width=2)
    # brass plinth reveal + warm LED under-counter glow strip
    quad_dr(dr, [P.proj(dx0, 0.0, dz0 - 0.03), P.proj(dx1, 0.0, dz0 - 0.03), P.proj(dx1, 0.06, dz0 - 0.03), P.proj(dx0, 0.06, dz0 - 0.03)], metal_rgb)
    la, lb = P.proj(dx0, 0.06, dz0 - 0.05), P.proj(dx1, 0.06, dz0 - 0.05)
    dr.line([la, lb], fill=light_rgb, width=4)
    # dark stone countertop with overhang + brass trim line
    quad_dr(dr, [P.proj(dx0 - 0.08, dh - 0.08, dz0 - 0.08), P.proj(dx1 + 0.08, dh - 0.08, dz0 - 0.08),
                 P.proj(dx1 + 0.08, dh - 0.08, dz1 + 0.05), P.proj(dx0 - 0.08, dh - 0.08, dz1 + 0.05)], dark_rgb)
    quad_dr(dr, [P.proj(dx0 - 0.08, dh - 0.08, dz0 - 0.08), P.proj(dx1 + 0.08, dh - 0.08, dz0 - 0.08),
                 P.proj(dx1 + 0.08, dh, dz0 - 0.08), P.proj(dx0 - 0.08, dh, dz0 - 0.08)], metal_rgb)
    # small desk lamps / monitors on counter
    for mx in (-2.1, -0.7, 0.7, 2.1):
        m0 = P.proj(mx - 0.28, dh, dz0 + 0.35)
        m1 = P.proj(mx + 0.28, dh + 0.36, dz0 + 0.35)
        dr.rectangle([m0[0], m1[1], m1[0], m0[1]], fill=(32, 34, 38), outline=metal_rgb, width=2)
        sp = P.proj(mx, dh + 0.18, dz0 + 0.33)
        dr.rectangle([sp[0] - 18, sp[1] - 10, sp[0] + 18, sp[1] + 10], fill=(70, 92, 104))

    # Hanging sculptural ring chandeliers from ceiling (3 clusters receding)
    for cz_ch, r_ch in ((5.4, 1.65), (8.8, 1.30), (12.2, 1.05)):
        hang_y = 5.9 if cz_ch < 6 else 6.3
        cc = P.proj(0, hang_y, cz_ch)
        rx = r_ch * f / cz_ch
        ry = rx * 0.24
        # suspension cables to ceiling
        for ang in (0.3, 2.4, 4.5):
            topx = cc[0] + math.cos(ang) * rx
            topy = cc[1] + math.sin(ang) * ry
            ctop = P.proj(math.cos(ang) * r_ch, room_h, cz_ch + math.sin(ang) * r_ch * 0.2)
            dr.line([ctop, (topx, topy)], fill=(75, 68, 58), width=2)
        # outer warm glowing ring + inner brass ring
        dr.ellipse([cc[0] - rx, cc[1] - ry, cc[0] + rx, cc[1] + ry], outline=light_rgb, width=9)
        dr.ellipse([cc[0] - rx * 0.86, cc[1] - ry * 0.86, cc[0] + rx * 0.86, cc[1] + ry * 0.86], outline=metal_rgb, width=3)
        add_glow_dot(cc[0], cc[1], rx * 0.95, light_rgb, 0.55)
        # small pendant globes below ring
        for k in range(10):
            ang = k * math.tau / 10.0
            gx = cc[0] + math.cos(ang) * rx * 0.96
            gy = cc[1] + math.sin(ang) * ry * 0.96 + 8
            dr.line([(gx, gy - 8), (gx, gy + 6)], fill=metal_rgb, width=1)
            dr.ellipse([gx - 4, gy + 4, gx + 4, gy + 12], fill=light_rgb)
            add_glow_dot(gx, gy + 8, 14, light_rgb, 0.45)

    # Floor specular reflections (vertical soft streaks beneath lights / desk / emblem)
    refl = Image.new("RGB", (W, H), (0, 0, 0))
    rdr = ImageDraw.Draw(refl)
    # reflection of emblem and light coves on polished floor
    fl_top = min(f_fl[1], H - 2)
    for rx_c, rw, alpha in ((W * 0.5, 180, 48), (W * 0.28, 120, 30), (W * 0.72, 120, 30)):
        rdr.ellipse([rx_c - rw, fl_top, rx_c + rw, H], fill=tuple(int(c * alpha / 255) for c in light_rgb))
    refl = refl.filter(ImageFilter.GaussianBlur(38))
    base_np = np.array(img, dtype=np.float32)
    base_np += np.array(refl, dtype=np.float32) * 0.55

    # Add soft bloom from glow buffer
    glow_img = Image.fromarray(np.clip(glow, 0, 255).astype(np.uint8), "RGB").filter(ImageFilter.GaussianBlur(18))
    g_arr = np.array(glow_img, dtype=np.float32)
    # Screen-like additive bloom
    out = 255.0 - (255.0 - np.clip(base_np, 0, 255)) * (1.0 - np.clip(g_arr / 255.0, 0, 1) * 0.75)
    # Subtle vignette to frame the view
    yy, xx = np.mgrid[0:H, 0:W]
    vig = 1.0 - 0.14 * (((xx - W / 2) / (W / 2)) ** 2 + ((yy - H / 2) / (H / 2)) ** 2)
    out *= vig[..., None]

    # Fine micro-grain + very soft ambient shading so stone reads photographic, not flat vector
    rng_g = np.random.default_rng(seed + 999)
    grain_img = rng_g.normal(0, 2.6, (H, W, 1)).astype(np.float32)
    out = out + grain_img + (grain_img * 0.4)
    # warm side wall-washer glow pools on elevator piers
    for wx in (int(W * 0.13), int(W * 0.87)):
        for wy in (int(H * 0.36), int(H * 0.48), int(H * 0.60)):
            add_glow_dot(wx, wy, 75, light_rgb, 0.10)
    glow2 = Image.fromarray(np.clip(glow, 0, 255).astype(np.uint8), "RGB").filter(ImageFilter.GaussianBlur(42))
    out = 255.0 - (255.0 - np.clip(out, 0, 255)) * (1.0 - np.array(glow2, dtype=np.float32) / 255.0 * 0.35)
    final = Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), "RGB")
    final.save(os.path.join(OUT_DIR, f"lobby_interior_{idx}.png"))
    print(f"saved lobby_interior_{idx}.png", flush=True)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    make_granite()
    print("saved stone_granite.png + normal", flush=True)
    make_interior(0, (214, 200, 178), (54, 44, 36), (150, 126, 88), (132, 98, 66), (255, 214, 150), 101)
    make_interior(1, (188, 191, 190), (42, 44, 46), (118, 116, 108), (72, 96, 88), (255, 222, 172), 202)
    make_interior(2, (226, 214, 194), (48, 36, 28), (172, 134, 88), (112, 76, 48), (255, 208, 142), 303)


if __name__ == "__main__":
    main()
