"""Shared offline geometry / formula helpers for HK office ground-floor lobbies.

Re-reads live files on every run (no stale caches):
  - engine/scripts/KowloonMesh.cs   -> exact C# IsOfficeGroup body translated to Python
  - engine/scripts/HongKongWorkshop.cs -> exact buildingKey expression
  - routes/kowloon.bin (KHK2), night-district.bin (HKD1), street-visible.bin
"""
import csv
import math
import os
import re
import struct

import numpy as np
from scipy.spatial import cKDTree
from shapely import orient_polygons
from shapely.geometry import LineString, Point, Polygon
import shapely
from shapely.ops import linemerge, polygonize, unary_union

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
ROUTE_DIR = os.path.join(ROOT, "release", "godot", "assets", "models", "hongkong", "routes")
SCRIPTS_DIR = os.path.join(ROOT, "engine", "scripts")
REF_DIR = os.path.join(ROOT, "art_sources", "hongkong_reference")

GROUND = 4.78
LENGTH = 21044.531

WIDENING = [
    (320.0, 756.5), (830.5, 1297.8), (1357.8, 1948.0), (2055.7, 2686.1), (2728.1, 2838.9),
    (2990.1, 3110.1), (3556.0, 4734.1), (6780.5, 7281.9), (7321.7, 7470.7), (7578.4, 7762.5),
    (7892.2, 8716.2), (9018.7, 9329.2), (9375.2, 9523.2), (9565.2, 9869.0), (10198.9, 10647.3),
    (11011.0, 11236.8), (11286.8, 11772.1), (11808.0, 11931.5), (12087.8, 12272.4), (12953.9, 14180.9),
    (14499.8, 15693.2), (17876.8, 18343.0), (20846.3, 21035.7),
]


def posmod(a, b):
    r = np.float32(np.mod(np.float32(a), np.float32(b)))
    if r != 0 and (r < 0) != (np.float32(b) < 0):
        r = np.float32(r + np.float32(b))
    return float(r)


def smoothstep(a, b, x):
    t = np.clip((np.asarray(x, dtype=np.float64) - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


class Circuit:
    def __init__(self, route_dir=ROUTE_DIR):
        self.centres = np.loadtxt(os.path.join(route_dir, "road-centres.csv"), delimiter=",", dtype=np.float64)
        self.n = len(self.centres)
        self.tree = cKDTree(self.centres)
        self.seg_a = self.centres
        self.seg_b = np.roll(self.centres, -1, axis=0)
        self.seg_v = self.seg_b - self.seg_a
        self.seg_l2 = np.maximum((self.seg_v ** 2).sum(1), 1e-9)

        prof = []
        with open(os.path.join(route_dir, "night-road.csv"), encoding="utf-8") as f:
            for row in csv.reader(f):
                if len(row) == 3:
                    prof.append((float(row[1]), int(row[2])))
        self.prof_hw = np.array([p[0] for p in prof], dtype=np.float64)
        m = len(prof)
        s_arr = np.arange(m) * (LENGTH / m)
        for a, b in WIDENING:
            mask = (s_arr >= a) & (s_arr <= b)
            edge = np.minimum(s_arr - a, b - s_arr)
            self.prof_hw[mask] += 0.5 * smoothstep(0.0, 38.0, edge[mask])

        self.structures = []
        with open(os.path.join(route_dir, "central-structures.csv"), encoding="utf-8") as f:
            for row in csv.reader(f):
                if len(row) == 5:
                    self.structures.append((float(row[0]), float(row[1]), float(row[2]), float(row[3]), row[4]))

    def half_width(self, s):
        s_mod = np.atleast_1d(np.mod(np.asarray(s, dtype=np.float64), LENGTH))
        m = len(self.prof_hw)
        idx = s_mod * m / LENGTH
        i = np.floor(idx).astype(int) % m
        f = idx - np.floor(idx)
        j = (i + 1) % m
        hw = self.prof_hw[i] * (1.0 - f) + self.prof_hw[j] * f
        # Tunnel bore narrowing (HongKongCircuit.HalfWidth)
        for st, en, rise, _, name in self.structures:
            if rise >= 0:
                continue
            distance = np.maximum(st - s_mod, s_mod - en)
            bore = 5.25 if (en - st) < 500 else (5.5 if name.startswith("西") else 3.65)
            w = smoothstep(0.0, 85.0, np.maximum(0.0, distance))
            hw = np.where(distance < 85.0, bore + (hw - bore) * w, hw)
        return hw

    def deck_height(self, s):
        sf = np.atleast_1d(np.mod(np.asarray(s, dtype=np.float64), LENGTH))
        out = np.full(sf.shape, 5.0, dtype=np.float64)
        for st, en, rise, ramp, _ in self.structures:
            d = np.minimum(sf - st, en - sf)
            hit = d >= 0
            den = min(ramp, 145.0) if rise < -10 else ramp
            out[hit] = 5.0 + rise * smoothstep(0.0, 1.0, d[hit] / den)
        return out

    def near_structure(self, s, pad=20.0):
        sf = np.atleast_1d(np.mod(np.asarray(s, dtype=np.float64), LENGTH))
        m = np.zeros(sf.shape, dtype=bool)
        for st, en, _, _, _ in self.structures:
            m |= (sf >= st - pad) & (sf <= en + pad)
        return m

    def tunnel_or_approach(self, s):
        sf = np.atleast_1d(np.mod(np.asarray(s, dtype=np.float64), LENGTH))
        m = np.zeros(sf.shape, dtype=bool)
        for st, en, rise, _, _ in self.structures:
            if rise < 0:
                lead = 58.0 if (en - st) > 500 else 0.0
                m |= (sf >= st - lead) & (sf <= en)
        return m

    def project(self, xz):
        pts = np.atleast_2d(np.asarray(xz, dtype=np.float64))
        _, idxs = self.tree.query(pts, k=8)
        best_d2 = np.full(len(pts), np.inf)
        best_i = np.zeros(len(pts), dtype=int)
        best_t = np.zeros(len(pts))
        for k in range(idxs.shape[1]):
            i = idxs[:, k]
            a = self.seg_a[i]
            v = self.seg_v[i]
            t = np.clip(((pts - a) * v).sum(1) / self.seg_l2[i], 0.0, 1.0)
            q = a + v * t[:, None]
            d2 = ((pts - q) ** 2).sum(1)
            m = d2 < best_d2
            best_d2[m] = d2[m]
            best_i[m] = i[m]
            best_t[m] = t[m]
        i = best_i
        q = self.seg_a[i] + self.seg_v[i] * best_t[:, None]
        s = np.mod((i + best_t) * (LENGTH / self.n), LENGTH)
        tx = self.seg_v[i, 0] / np.sqrt(self.seg_l2[i])
        tz = self.seg_v[i, 1] / np.sqrt(self.seg_l2[i])
        lat = np.abs((pts[:, 0] - q[:, 0]) * tz - (pts[:, 1] - q[:, 1]) * tx)
        road_y = self.deck_height(s)
        return q, s, np.sqrt(best_d2), lat, road_y

    def clear_carriageway(self, xz, margin):
        _, s, dist, lat, road_y = self.project(xz)
        hw = self.half_width(s) + margin
        # ClearOfCarriageway also returns true when p.Y < roadY - 1.3 (not applicable on ground)
        return (dist >= hw) & (lat >= hw)


def _c_expr_to_py(expr):
    expr = expr.strip()
    expr = expr.replace("Mathf.PosMod", "posmod")
    expr = re.sub(r"(?<![\w.])(\d*\.\d+|\d+)f(?![\w.])", r"\1", expr)
    # C# simple ternary cond ? a : b (no nested ternary in IsOfficeGroup)
    for _ in range(8):
        nxt = re.sub(r"([A-Za-z0-9_]+(?:\s*[><=!]+\s*[0-9.]+)?)\s*\?\s*([^?:()]+)\s*:\s*([^?:()]+)", r"(\2 if \1 else \3)", expr)
        if nxt == expr:
            break
        expr = nxt
    expr = expr.replace("&&", " and ").replace("||", " or ")
    expr = re.sub(r"!(?!=)", " not ", expr)
    expr = re.sub(r"\btrue\b", "True", expr)
    expr = re.sub(r"\bfalse\b", "False", expr)
    return expr


def load_office_formula(scripts_dir=SCRIPTS_DIR):
    path = os.path.join(scripts_dir, "KowloonMesh.cs")
    text = open(path, encoding="utf-8").read()
    m = re.search(r"static\s+bool\s+IsOfficeGroup\s*\(\s*float\s+seed\s*,\s*float\s+x\s*,\s*float\s+z\s*\)\s*\{", text)
    if not m:
        raise RuntimeError("IsOfficeGroup not found in KowloonMesh.cs")
    depth = 1
    i = m.end()
    while i < len(text) and depth > 0:
        if text[i] == "{":
            depth += 1
        elif text[i] == "}":
            depth -= 1
        i += 1
    body = text[m.end():i - 1]
    stmts = []
    ret_expr = None
    for raw in body.split(";"):
        s = raw.strip()
        if not s:
            continue
        if s.startswith("return "):
            ret_expr = _c_expr_to_py(s[7:].strip())
        else:
            s = re.sub(r"^(float|bool)\s+", "", s)
            lhs, rhs = s.split("=", 1)
            stmts.append(f"{lhs.strip()} = {_c_expr_to_py(rhs)}")

    def is_office(seed, x, z):
        env = {"posmod": posmod, "seed": float(np.float32(seed)), "x": float(x), "z": float(z)}
        for line in stmts:
            exec(line, env)
        return bool(eval(ret_expr, env))

    wpath = os.path.join(scripts_dir, "HongKongWorkshop.cs")
    wtext = open(wpath, encoding="utf-8").read()
    bm = re.search(r"buildingKey\s*=\s*new\s*Vector2\s*\(\s*Mathf\.PosMod\s*\(\s*(.*?)\s*,\s*1f\s*\)", wtext)
    if not bm:
        raise RuntimeError("buildingKey formula not found in HongKongWorkshop.cs")
    key_expr = bm.group(1).strip().replace("Mathf.PosMod", "posmod")

    def building_key_x(x0, z0):
        env = {"posmod": posmod, "x0": np.float32(x0), "z0": np.float32(z0)}
        # Evaluate C# float ops in float32: x0*.01371f + z0*.04313f
        raw = key_expr.replace("ring[0].X", "x0").replace("ring[0].Y", "z0")
        raw = re.sub(r"(?<!\d)\.(\d+)", r"0.\1", raw)
        ex = re.sub(r"(\d+\.\d+|\d+)f", r"np.float32(\1)", raw)
        return float(posmod(eval(ex, {"np": np, "posmod": posmod, "x0": np.float32(x0), "z0": np.float32(z0)}), np.float32(1.0)))

    return is_office, building_key_x, body.strip(), key_expr


def slice_part_lines(v, tri, ycut, snap=0.25):
    import shapely
    if len(tri) == 0:
        return []
    tv = v[tri].astype(np.float64)
    ntri = len(tv)
    p_a = np.full((ntri, 2), np.nan)
    p_b = np.full((ntri, 2), np.nan)
    cnt = np.zeros(ntri, dtype=np.int32)
    for i, j in ((0, 1), (1, 2), (2, 0)):
        y0, y1 = tv[:, i, 1], tv[:, j, 1]
        idx = np.nonzero((y0 < ycut) != (y1 < ycut))[0]
        if len(idx) == 0:
            continue
        u = (ycut - y0[idx]) / (y1[idx] - y0[idx])
        x = tv[idx, i, 0] + u * (tv[idx, j, 0] - tv[idx, i, 0])
        z = tv[idx, i, 2] + u * (tv[idx, j, 2] - tv[idx, i, 2])
        c0 = cnt[idx]
        p_a[idx[c0 == 0]] = np.stack([x[c0 == 0], z[c0 == 0]], 1)
        p_b[idx[c0 >= 1]] = np.stack([x[c0 >= 1], z[c0 >= 1]], 1)
        cnt[idx] = c0 + 1
    valid = cnt == 2
    if valid.sum() < 3:
        return []
    a = p_a[valid]
    b = p_b[valid]
    if snap > 0:
        a = np.round(a / snap) * snap
        b = np.round(b / snap) * snap
    keep = np.hypot(b[:, 0] - a[:, 0], b[:, 1] - a[:, 1]) >= 0.05
    a, b = a[keep], b[keep]
    if len(a) < 3:
        return []
    coords = np.stack([a, b], 1)
    return list(shapely.linestrings(coords))


def slice_part_footprint(v, tri, ycut, min_area=24.0, simplify=0.32, snap=0.25):
    if len(tri) == 0:
        return []
    lines = slice_part_lines(v, tri, ycut, snap=snap)
    if len(lines) < 3:
        return []
    try:
        u = shapely.union_all(lines, grid_size=0.05)
        faces = [cp for cp in polygonize(u) if cp.area >= min_area]
        u2 = shapely.union_all(faces, grid_size=0.05) if faces else Polygon()
    except Exception:
        return []
    if u2.is_empty:
        return []
    u2 = u2.buffer(0)
    pieces = list(u2.geoms) if u2.geom_type == "MultiPolygon" else [u2]
    out = []
    for pc in pieces:
        if pc.geom_type != "Polygon" or pc.area < min_area:
            continue
        if not pc.is_valid:
            pc = pc.buffer(0)
            if pc.geom_type != "Polygon" or pc.area < min_area:
                continue
        pc = orient_polygons(pc.simplify(simplify, preserve_topology=True).buffer(0), exterior_cw=False)
        if pc.geom_type == "Polygon" and pc.area >= min_area and pc.length >= 20.0:
            out.append(pc)
    return out


def load_kowloon_seed_buildings(route_dir=ROUTE_DIR, circ=None, max_route_dist=135.0):
    """Ground footprints grouped by exact seed_int. Returns (all_buildings, height_upper_lookup)."""
    by_seed = {}
    with open(os.path.join(route_dir, "kowloon.bin"), "rb") as f:
        assert f.read(4) == b"KHK2"
        cells, _ = struct.unpack("<ii", f.read(8))
        for c in range(cells):
            (nparts,) = struct.unpack("<i", f.read(4))
            hdr = [struct.unpack("<iiff", f.read(16)) for _ in range(nparts)]
            nv, ni = struct.unpack("<ii", f.read(8))
            v = np.frombuffer(f.read(nv * 12), dtype="<f4").reshape(-1, 3)
            tri = np.frombuffer(f.read(ni * 4), dtype="<i4").reshape(-1, 3)
            if circ is not None:
                gx = [v[:, 0].min(), v[:, 0].max(), v[:, 0].min(), v[:, 0].max()]
                gz = [v[:, 2].min(), v[:, 2].min(), v[:, 2].max(), v[:, 2].max()]
                _, _, dd, _, _ = circ.project(np.column_stack([gx, gz]))
                if dd.min() > max_route_dist + 90.0:
                    continue
            bounds = np.cumsum([0] + [h[0] for h in hdr])
            part_of_tri = np.searchsorted(bounds[1:], tri[:, 0], side="right")
            for p, (L, enc, bot, top) in enumerate(hdr):
                if bot > 7.2 or top - bot < 3.0 or top < 9.5 or L < 24:
                    continue
                if enc < 0:
                    code = -enc - 1
                    seed_i = code % 65521
                else:
                    seed_i = enc % 65521
                ycut = max(6.35, min(6.9, bot + 1.3))
                if ycut <= bot + 0.25 or ycut >= top - 0.25:
                    continue
                tsel = tri[part_of_tri == p]
                if len(tsel) < 12:
                    continue
                polys = slice_part_footprint(v, tsel, ycut, min_area=30.0, simplify=0.3, snap=0.3)
                # upper slice at ~12m to ensure straight vertical facade over lobby height
                up_polys = []
                if top > 13.5:
                    ucut = min(13.0, max(11.5, bot + 5.5))
                    if ucut < top - 0.4:
                        up_polys = slice_part_footprint(v, tsel, ucut, min_area=30.0, simplify=0.35, snap=0.3)
                if not polys:
                    continue
                up_union_part = unary_union(up_polys).buffer(0) if up_polys else None
                entry = by_seed.setdefault(seed_i, [])
                for pc in polys:
                    if circ is not None:
                        cx, cz = pc.representative_point().x, pc.representative_point().y
                        _, _, dd, _, _ = circ.project(np.array([[cx, cz]]))
                        if dd[0] > max_route_dist:
                            continue
                    entry.append((pc, top, up_union_part))

    buildings = []
    for seed_i, items in by_seed.items():
        polys = [it[0] for it in items]
        u = shapely.union_all(polys, grid_size=0.05).buffer(0)
        comps = list(u.geoms) if u.geom_type == "MultiPolygon" else [u]
        seed = float(np.float32(seed_i / 65521.0))
        for comp in comps:
            if comp.geom_type != "Polygon" or comp.area < 120.0:
                continue
            comp = comp.buffer(0)
            if not comp.is_valid or comp.geom_type != "Polygon":
                continue
            contrib = [(pc, t, upu) for pc, t, upu in items if pc.intersects(comp) and pc.intersection(comp).area > 1.0]
            tops = [t for _, t, _ in contrib]
            top = max(tops) if tops else 12.0
            bld_h = max(top - GROUND, 0.0)
            # vertical wall backing: ground poly, plus upper union where present
            ups = [upu for _, _, upu in contrib if upu is not None and not upu.is_empty]
            up_union = unary_union(ups).buffer(0) if ups else None
            buildings.append(dict(seed=seed, seed_i=seed_i, poly=comp, up_poly=up_union,
                                  height=bld_h, top=top, src="khk2"))
    return buildings


def load_hkd1_buildings(route_dir=ROUTE_DIR):
    out = []
    vis_path = os.path.join(route_dir, "street-visible.bin")
    vis = np.fromfile(vis_path, dtype=np.uint8) if os.path.exists(vis_path) else None
    with open(os.path.join(route_dir, "night-district.bin"), "rb") as f:
        assert f.read(4) == b"HKD1"
        cnt = struct.unpack("<i", f.read(4))[0]
        for i in range(cnt):
            h, st = struct.unpack("<ff", f.read(8))
            f.read(2)
            n = struct.unpack("<H", f.read(2))[0]
            ring = np.frombuffer(f.read(n * 8), dtype="<f4").reshape(-1, 2).copy()
            if vis is not None and (i >= len(vis) or vis[i] == 0):
                continue
            if h < 40.0 or n < 3:
                continue
            poly = Polygon(ring).buffer(0)
            if poly.geom_type != "Polygon":
                pieces = [g for g in poly.geoms if g.geom_type == "Polygon"] if hasattr(poly, "geoms") else []
                if not pieces:
                    continue
                poly = max(pieces, key=lambda g: g.area)
            if poly.area < 120 or poly.length < 36:
                continue
            poly = orient_polygons(poly.simplify(0.08, preserve_topology=True).buffer(0), exterior_cw=False)
            out.append(dict(seed=None, poly=poly, height=float(h), top=GROUND + float(h), src="hkd1",
                            ring0=(float(ring[0, 0]), float(ring[0, 1]))))
    return out


def load_water_polys(route_dir=ROUTE_DIR):
    with open(os.path.join(route_dir, "harbour.bin"), "rb") as f:
        assert f.read(4) == b"HKW2"
        f.read(4)
        (cnt,) = struct.unpack("<i", f.read(4))
        raw = np.frombuffer(f.read(cnt * 36), dtype="<f4").reshape(cnt, 3, 3)
        tris = raw[:, :, [0, 2]].copy()
    polys = []
    for t in tris:
        p = Polygon(t).buffer(0)
        if p.area > 0.5:
            polys.append(p)
    return unary_union(polys)
