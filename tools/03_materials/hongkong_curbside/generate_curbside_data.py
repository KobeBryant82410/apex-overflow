"""Offline generator for Hong Kong ground-floor shop bays and curbside/open-space props.

Reads fresh every run (never uses stale caches):
  - routes/kowloon.bin (KHK2 cross-section ground footprints + raw vertical wall slice rays)
  - routes/night-district.bin (HKD1 visible footprint rings, land ground, parks, side roads)
  - routes/street-visible.bin (HKD1 visibility mask)
  - routes/harbour.bin (HKW2 Victoria Harbour water triangles -> never place on water)
  - routes/pavement.bin, street-apron.bin (surveyed pedestrian hard surfaces)
  - routes/road-centres.csv, night-road.csv, central-structures.csv (exact circuit geometry)
  - routes/local-trees.csv, local-pits.csv, local-seats.csv, pavement-infill.csv, medians.csv,
    tactile.csv, footbridge-piers.csv (existing furniture/tree obstacle avoidance)
  - art_sources/hongkong_reference/landmark_runtime_truth.csv (baked landmark runtime AABBs)

Outputs (only these new route CSVs):
  release/godot/assets/models/hongkong/routes/curbside-shops.csv
  release/godot/assets/models/hongkong/routes/curbside-props.csv

Usage: python tools/03_materials/hongkong_curbside/generate_curbside_data.py [--out-dir DIR]
"""
import argparse
import collections
import csv
import math
import os
import struct
import time

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import distance_transform_edt
from scipy.spatial import cKDTree
from shapely import orient_polygons
from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import linemerge, polygonize, unary_union
from shapely.strtree import STRtree

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
ROUTE_DIR = os.path.join(ROOT, "release", "godot", "assets", "models", "hongkong", "routes")
WORK_DIR = os.path.join(ROOT, "logs", "hk-curbside-work")

LENGTH = 21044.531
GROUND = 4.78
BASE_Y = 4.80

WIDENING = [
    (320.0, 756.5), (830.5, 1297.8), (1357.8, 1948.0), (2055.7, 2686.1), (2728.1, 2838.9),
    (2990.1, 3110.1), (3556.0, 4734.1), (6780.5, 7281.9), (7321.7, 7470.7), (7578.4, 7762.5),
    (7892.2, 8716.2), (9018.7, 9329.2), (9375.2, 9523.2), (9565.2, 9869.0), (10198.9, 10647.3),
    (11011.0, 11236.8), (11286.8, 11772.1), (11808.0, 11931.5), (12087.8, 12272.4), (12953.9, 14180.9),
    (14499.8, 15693.2), (17876.8, 18343.0), (20846.3, 21035.7),
]


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


class Circuit:
    def __init__(self, route_dir):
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
        return self.prof_hw[i] * (1.0 - f) + self.prof_hw[j] * f

    def deck_height(self, s):
        sf = np.atleast_1d(np.mod(np.asarray(s, dtype=np.float64), LENGTH))
        out = np.full(sf.shape, 5.0, dtype=np.float64)
        for st, en, rise, ramp, _ in self.structures:
            d = np.minimum(sf - st, en - sf)
            hit = d >= 0
            den = min(ramp, 145.0) if rise < -10 else ramp
            out[hit] = 5.0 + rise * (smoothstep(0.0, 1.0, d[hit] / den))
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
        """Replicate world.Route.Project + ClearOfCarriageway lateral/distance terms."""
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
        # tangent along segment -> right vector = (tz, -tx)
        tx = self.seg_v[i, 0] / np.sqrt(self.seg_l2[i])
        tz = self.seg_v[i, 1] / np.sqrt(self.seg_l2[i])
        lat = np.abs((pts[:, 0] - q[:, 0]) * tz - (pts[:, 1] - q[:, 1]) * tx)
        road_y = self.deck_height(s)
        return q, s, np.sqrt(best_d2), lat, road_y

    def clear_carriageway(self, xz, margin):
        _, s, dist, lat, road_y = self.project(xz)
        hw = self.half_width(s) + margin
        return (dist >= hw) & (lat >= hw)


class SpatialHash:
    """Simple 2D spatial hash of placed prop circles/rects for fast overlap checks."""

    def __init__(self, cell=4.0):
        self.cell = cell
        self.cells = {}
        self.items = []  # (cx, cz, radius, kind)

    def _key(self, x, z):
        return (int(math.floor(x / self.cell)), int(math.floor(z / self.cell)))

    def add(self, x, z, r, kind=0):
        self.items.append((x, z, r, kind))
        cx, cz = self._key(x, z)
        reach = int(math.ceil((r + 4.0) / self.cell))
        for dx in range(-reach, reach + 1):
            for dz in range(-reach, reach + 1):
                self.cells.setdefault((cx + dx, cz + dz), []).append(len(self.items) - 1)

    def free(self, x, z, r, min_gap=0.0, kinds=None):
        cx, cz = self._key(x, z)
        ids = set()
        reach = int(math.ceil((r + min_gap + 4.0) / self.cell))
        for dx in range(-reach, reach + 1):
            for dz in range(-reach, reach + 1):
                ids.update(self.cells.get((cx + dx, cz + dz), ()))
        for i in ids:
            ox, oz, orad, okind = self.items[i]
            if kinds is not None and okind not in kinds:
                continue
            if math.hypot(x - ox, z - oz) < r + orad + min_gap:
                return False
        return True


def load_hkd1(route_dir):
    path = os.path.join(route_dir, "night-district.bin")
    hkds = []
    with open(path, "rb") as f:
        assert f.read(4) == b"HKD1"
        cnt = struct.unpack("<i", f.read(4))[0]
        vis = np.fromfile(os.path.join(route_dir, "street-visible.bin"), dtype=np.uint8)
        for i in range(cnt):
            h, st = struct.unpack("<ff", f.read(8))
            f.read(2)
            n = struct.unpack("<H", f.read(2))[0]
            ring = np.frombuffer(f.read(n * 8), dtype="<f4").reshape(-1, 2).copy()
            visible = i >= len(vis) or vis[i] != 0
            hkds.append((i, h, st, ring, visible))
        # remainder of night-district.bin: harbour water tris, land ground, parks, quay, roads, trees
        (htris,) = struct.unpack("<i", f.read(4))
        f.seek(htris * 24, 1)

        def read_tris():
            (c,) = struct.unpack("<i", f.read(4))
            return np.frombuffer(f.read(c * 24), dtype="<f4").reshape(c, 3, 2).copy()

        pave_land = read_tris()
        parks = read_tris()
        (nbanks,) = struct.unpack("<i", f.read(4))
        for _ in range(nbanks):
            (nc,) = struct.unpack("<H", f.read(2))
            f.seek(nc * 8, 1)
        (nroads,) = struct.unpack("<i", f.read(4))
        road_quads = []
        for _ in range(nroads):
            half = struct.unpack("<f", f.read(4))[0] * 0.5
            (nc,) = struct.unpack("<H", f.read(2))
            pts = np.frombuffer(f.read(nc * 8), dtype="<f4").reshape(-1, 2).copy()
            for j in range(len(pts) - 1):
                a, b = pts[j], pts[j + 1]
                e = np.array([-(b - a)[1], (b - a)[0]])
                ln = np.linalg.norm(e)
                if ln < 1e-6:
                    continue
                e = e / ln * half
                road_quads.append(np.array([a - e, a + e, b + e, b - e]))
    return hkds, pave_land, parks, np.array(road_quads)


def load_water_tris(route_dir):
    with open(os.path.join(route_dir, "harbour.bin"), "rb") as f:
        assert f.read(4) == b"HKW2"
        f.read(4)
        (cnt,) = struct.unpack("<i", f.read(4))
        raw = np.frombuffer(f.read(cnt * 36), dtype="<f4").reshape(cnt, 3, 3)
        return raw[:, :, [0, 2]].copy()


def load_land_tris(route_dir, circ):
    out = []
    for fname in ("pavement.bin", "street-apron.bin"):
        with open(os.path.join(route_dir, fname), "rb") as f:
            (cnt,) = struct.unpack("<i", f.read(4))
            arr = np.frombuffer(f.read(cnt * 24), dtype="<f4").reshape(cnt, 3, 2).copy()
        cent = arr.mean(1)
        _, _, d, _, _ = circ.project(cent)
        out.append(arr[d < 130.0])
    return np.vstack(out)


def raster_mask(polys_or_tris, bounds, res=1.0, is_tri=True):
    minx, minz, maxx, maxz = bounds
    w = int(math.ceil((maxx - minx) / res)) + 1
    h = int(math.ceil((maxz - minz) / res)) + 1
    im = Image.new("L", (w, h), 0)
    dr = ImageDraw.Draw(im)
    if is_tri:
        for t in polys_or_tris:
            dr.polygon([((x - minx) / res, (z - minz) / res) for x, z in t], fill=255)
    else:
        for p in polys_or_tris:
            dr.polygon([((x - minx) / res, (z - minz) / res) for x, z in p], fill=255)
    return np.array(im) > 0


def slice_parts(circ):
    """Extract non-convex ground cross-section polygons per KHK2 part and raw wall slice lines."""
    part_footprints = []  # (poly, bot, top, height)
    wall_seeds = []
    raw_seg_low = []      # segments at y=5.8
    raw_seg_high = []     # segments at y=7.6
    t0 = time.time()
    with open(os.path.join(ROUTE_DIR, "kowloon.bin"), "rb") as f:
        assert f.read(4) == b"KHK2"
        cells, _models = struct.unpack("<ii", f.read(8))
        for c in range(cells):
            (nparts,) = struct.unpack("<i", f.read(4))
            hdr = [struct.unpack("<iiff", f.read(16)) for _ in range(nparts)]
            nv, ni = struct.unpack("<ii", f.read(8))
            v = np.frombuffer(f.read(nv * 12), dtype="<f4").reshape(-1, 3).copy()
            tri = np.frombuffer(f.read(ni * 4), dtype="<i4").reshape(-1, 3)
            minx, minz = v[:, 0].min(), v[:, 2].min()
            maxx, maxz = v[:, 0].max(), v[:, 2].max()
            gx, gz = np.meshgrid(np.linspace(minx, maxx, 6), np.linspace(minz, maxz, 6))
            _, _, dd, _, _ = circ.project(np.column_stack([gx.ravel(), gz.ravel()]))
            if dd.min() > 105.0:
                continue
            bounds = np.cumsum([0] + [h[0] for h in hdr])
            p_idx = np.searchsorted(bounds[1:], tri.min(axis=1), side="right")
            p_idx2 = np.searchsorted(bounds[1:], tri.max(axis=1), side="right")
            same_part = p_idx == p_idx2

            def slice_lines(tsel, ycut, snap=0.0):
                tv = v[tsel]
                yz = tv[:, :, 1]
                m = ((yz[:, 0] < ycut) != (yz[:, 1] < ycut)) | ((yz[:, 1] < ycut) != (yz[:, 2] < ycut)) | ((yz[:, 2] < ycut) != (yz[:, 0] < ycut))
                tva = tv[m]
                lines = []
                for tri3 in tva:
                    pts = []
                    for i, j in ((0, 1), (1, 2), (2, 0)):
                        y0, y1 = tri3[i, 1], tri3[j, 1]
                        if (y0 < ycut) != (y1 < ycut):
                            u = (ycut - y0) / (y1 - y0)
                            pts.append((float(tri3[i, 0] + u * (tri3[j, 0] - tri3[i, 0])),
                                        float(tri3[i, 2] + u * (tri3[j, 2] - tri3[i, 2]))))
                    if len(pts) == 2:
                        x0, z0, x1, z1 = pts[0][0], pts[0][1], pts[1][0], pts[1][1]
                        if math.hypot(x1 - x0, z1 - z0) < 0.03:
                            continue
                        if snap > 0:
                            xs0, zs0 = round(x0 / snap) * snap, round(z0 / snap) * snap
                            xs1, zs1 = round(x1 / snap) * snap, round(z1 / snap) * snap
                            if math.hypot(xs1 - xs0, zs1 - zs0) < 0.05:
                                continue
                            lines.append(LineString([(xs0, zs0), (xs1, zs1)]))
                        else:
                            lines.append(LineString([(x0, z0), (x1, z1)]))
                return lines

            # Direct vertical wall panel seeds from ground-floor triangles (handles open scan shells)
            va = v[tri[:, 0]]; vb = v[tri[:, 1]]; vc = v[tri[:, 2]]
            cr = np.cross(vb - va, vc - va)
            crl = np.linalg.norm(cr, axis=1) + 1e-9
            y0m = np.minimum(np.minimum(va[:, 1], vb[:, 1]), vc[:, 1])
            y1m = np.maximum(np.maximum(va[:, 1], vb[:, 1]), vc[:, 1])
            vmask = (np.abs(cr[:, 1]) / crl < 0.16) & (y0m < 6.05) & (y1m > 7.55) & ((y1m - y0m) > 1.6)
            vtri = tri[vmask]
            if len(vtri):
                for t3 in vtri:
                    # find longest horizontal edge span at ground
                    p0, p1, p2 = v[t3[0]], v[t3[1]], v[t3[2]]
                    edges = ((p0, p1), (p1, p2), (p2, p0))
                    best_e = max(edges, key=lambda e: math.hypot(e[1][0] - e[0][0], e[1][2] - e[0][2]))
                    span = math.hypot(best_e[1][0] - best_e[0][0], best_e[1][2] - best_e[0][2])
                    if span < 2.2:
                        continue
                    # slice point at y=6.3
                    cross_pts = []
                    for ii, jj in ((0, 1), (1, 2), (2, 0)):
                        yy0, yy1 = v[t3[ii]][1], v[t3[jj]][1]
                        if (yy0 < 6.3) != (yy1 < 6.3):
                            u = (6.3 - yy0) / (yy1 - yy0)
                            cross_pts.append((v[t3[ii]][0] + u * (v[t3[jj]][0] - v[t3[ii]][0]),
                                              v[t3[ii]][2] + u * (v[t3[jj]][2] - v[t3[ii]][2])))
                    if len(cross_pts) != 2:
                        continue
                    px = (cross_pts[0][0] + cross_pts[1][0]) * 0.5
                    pz = (cross_pts[0][1] + cross_pts[1][1]) * 0.5
                    _, ss, dd, _, _ = circ.project(np.array([[px, pz]]))
                    if dd[0] < 9.5 or dd[0] > 50.0:
                        continue
                    # normal in XZ from edge direction: outward candidates
                    ex = cross_pts[1][0] - cross_pts[0][0]; ez = cross_pts[1][1] - cross_pts[0][1]
                    el = math.hypot(ex, ez)
                    if el < 0.4:
                        continue
                    nx, nz = ez / el, -ex / el
                    wall_seeds.append((px, pz, nx, nz, float(ss[0]), span))

            for p, (L, enc, bot, top) in enumerate(hdr):
                if top < 11.0 or top - bot < 7.5 or bot > 6.2 or bot < -6.0:
                    continue
                if L < 30:
                    continue
                pv = v[bounds[p]:bounds[p + 1]]
                bx0, bz0 = pv[:, 0].min(), pv[:, 2].min()
                bx1, bz1 = pv[:, 0].max(), pv[:, 2].max()
                if (bx1 - bx0) < 4.5 or (bz1 - bz0) < 4.5 or (bx1 - bx0) * (bz1 - bz0) > 110000:
                    continue
                gx, gz = np.meshgrid(np.linspace(bx0, bx1, 4), np.linspace(bz0, bz1, 4))
                _, _, pd, _, _ = circ.project(np.column_stack([gx.ravel(), gz.ravel()]))
                if pd.min() > 88.0:
                    continue
                tsel = tri[same_part & (p_idx == p)]
                if len(tsel) < 12:
                    continue
                ycut = max(6.35, min(6.9, bot + 1.3))
                if ycut > top - 1.5:
                    continue
                s_mid = slice_lines(tsel, ycut, snap=0.35)
                if len(s_mid) < 6:
                    continue
                merged = linemerge(s_mid)
                faces = [cp for cp in polygonize(merged) if cp.area >= 6.0]
                if not faces:
                    continue
                # Union of polygonized faces removes interior partition walls and gives the true
                # non-convex building cross-section footprint (not a convex hull!).
                foot = unary_union(faces).buffer(0)
                pieces = list(foot.geoms) if foot.geom_type == "MultiPolygon" else [foot]
                for pc in pieces:
                    if pc.geom_type != "Polygon" or pc.area < 32:
                        continue
                    pc = orient_polygons(pc.simplify(0.38, preserve_topology=True).buffer(0), exterior_cw=False)
                    if pc.geom_type != "Polygon" or pc.area < 32 or pc.length < 24:
                        continue
                    part_footprints.append((pc, bot, top, top - bot))

                # Raw vertical wall slice lines at two shopfront heights for true triangle backing tests
                for yline, sink in ((5.8, raw_seg_low), (7.6, raw_seg_high)):
                    for ls in slice_lines(tsel, yline, snap=0.0):
                        a, b = ls.coords[0], ls.coords[1]
                        sink.append((a[0], a[1], b[0], b[1]))

    # Pre-filter raw wall segments to within 90m of route for fast hashing
    def pack(segs):
        arr = np.array(segs, dtype=np.float64).reshape(-1, 4)
        mx = (arr[:, 0] + arr[:, 2]) * 0.5
        mz = (arr[:, 1] + arr[:, 3]) * 0.5
        _, _, d, _, _ = circ.project(np.column_stack([mx, mz]))
        return arr[d < 95.0]

    seg_lo = pack(raw_seg_low)
    seg_hi = pack(raw_seg_high)

    def seg_grid(arr, cell=8.0):
        g = {}
        for i in range(len(arr)):
            x0, z0, x1, z1 = arr[i]
            for gx in range(int(math.floor(min(x0, x1) / cell)), int(math.floor(max(x0, x1) / cell)) + 1):
                for gz in range(int(math.floor(min(z0, z1) / cell)), int(math.floor(max(z0, z1) / cell)) + 1):
                    g.setdefault((gx, gz), []).append(i)
        return g, cell

    # deduplicate panel seeds by grid key, keep spread along wall
    ws_dedup = {}
    for w in wall_seeds:
        key = (round(w[0] / 2.2), round(w[1] / 2.2), round(w[2] * 3), round(w[3] * 3))
        ws_dedup[key] = w
    return part_footprints, (seg_lo, seg_grid(seg_lo)[0], 8.0), (seg_hi, seg_grid(seg_hi)[0], 8.0), list(ws_dedup.values())


def ray_wall_dist(ox, oz, dx, dz, arr_grid, maxd=2.45):
    arr, grid, cell = arr_grid
    idxs = set()
    for s in np.linspace(0.0, maxd, 4):
        gx, gz = int(math.floor((ox + s * dx) / cell)), int(math.floor((oz + s * dz) / cell))
        for ox2 in (-1, 0, 1):
            for oz2 in (-1, 0, 1):
                idxs.update(grid.get((gx + ox2, gz + oz2), ()))
    if not idxs:
        return None
    segs = arr[np.fromiter(idxs, dtype=int)]
    ax, az, bx, bz = segs[:, 0], segs[:, 1], segs[:, 2], segs[:, 3]
    ex, ez = bx - ax, bz - az
    den = -dx * ez + ex * dz
    m = np.abs(den) > 1e-9
    safe_den = np.where(m, den, 1.0)
    t = ((ax - ox) * (-ez) - (-ex) * (az - oz)) / safe_den
    u = (dx * (az - oz) - dz * (ax - ox)) / safe_den
    hit = m & (t >= 0.0) & (t <= maxd) & (u >= -1e-4) & (u <= 1.0001)
    return float(t[hit].min()) if hit.any() else None


def load_landmarks():
    lm_polys = []
    path = os.path.join(ROOT, "art_sources", "hongkong_reference", "landmark_runtime_truth.csv")
    if not os.path.exists(path):
        return lm_polys
    with open(path, encoding="utf-8") as f:
        r = csv.reader(f)
        next(r, None)
        for row in r:
            if len(row) < 11:
                continue
            try:
                xmin, ymin, zmin = float(row[3]), float(row[4]), float(row[5])
                xmax, ymax, zmax = float(row[6]), float(row[7]), float(row[8])
            except ValueError:
                continue
            if ymin < 6.2 and (ymax - ymin) > 6.0 and 0 < (xmax - xmin) * (zmax - zmin) < 45000:
                lm_polys.append(box(xmin - 0.2, zmin - 0.2, xmax + 0.2, zmax + 0.2))
    return lm_polys


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out-dir", default=ROUTE_DIR)
    args = ap.parse_args()
    os.makedirs(args.out_dir, exist_ok=True)
    os.makedirs(WORK_DIR, exist_ok=True)
    T0 = time.time()
    circ = Circuit(ROUTE_DIR)
    print("[curbside] route loaded", flush=True)

    hkds, pave_land, parks, road_quads = load_hkd1(ROUTE_DIR)
    water_tris = load_water_tris(ROUTE_DIR)
    walk_tris = load_land_tris(ROUTE_DIR, circ)

    # Build 1m ground/water/asphalt masks within 200m of route
    minx, minz = circ.centres.min(0) - 220
    maxx, maxz = circ.centres.max(0) + 220
    bounds = (minx, minz, maxx, maxz)
    print("[curbside] rasterizing ground masks...", flush=True)
    water_mask = raster_mask(water_tris, bounds, 1.0, True)
    pave_mask = raster_mask(pave_land, bounds, 1.0, True)
    parks_mask = raster_mask(parks, bounds, 1.0, True)
    walk_mask = raster_mask(walk_tris, bounds, 1.0, True)

    # Filter road quads near route before rasterizing (fast)
    rq_cent = road_quads.mean(1)
    _, _, rq_d, _, _ = circ.project(rq_cent)
    near_rq = road_quads[rq_d < 110.0]
    road_mask = raster_mask(near_rq, bounds, 1.0, False)
    # Pixels outside HongKongPavement/parks/walks are not assumed land for props unless land ground says land
    land_hard = (pave_mask | walk_mask) & (~water_mask) & (~road_mask)
    bare_ground = pave_mask & (~walk_mask) & (~parks_mask) & (~road_mask) & (~water_mask)
    dist_asphalt = distance_transform_edt(~road_mask)

    def mask_at(mask, x, z):
        ix = int(round((x - minx) / 1.0))
        iz = int(round((z - minz) / 1.0))
        if ix < 0 or iz < 0 or ix >= mask.shape[1] or iz >= mask.shape[0]:
            return False
        return bool(mask[iz, ix])

    # Building polygon sets
    part_foots, ray_lo, ray_hi, wall_seeds = slice_parts(circ)
    hkd_polys_all = []
    hkd_local = []
    for (bi, h, st, ring, visible) in hkds:
        if not visible:
            continue
        p = Polygon(ring)
        if not p.is_valid:
            p = p.buffer(0)
        if p.is_empty or p.geom_type != "Polygon":
            continue
        p = orient_polygons(p, exterior_cw=False)
        _, _, d, _, _ = circ.project(ring)
        if d.min() < 100.0:
            hkd_polys_all.append(p)
            if h >= 6.0 and p.area >= 35.0:
                hkd_local.append((bi, h, st, p))

    lm_polys = load_landmarks()
    solid_polys = [pf[0] for pf in part_foots] + hkd_polys_all + lm_polys
    solid_tree = STRtree(solid_polys)
    print(f"[curbside] KHK2 footprints={len(part_foots)} HKD1 near={len(hkd_polys_all)} (>=6m {len(hkd_local)}) landmarks={len(lm_polys)} ({time.time()-T0:.1f}s)", flush=True)

    # Existing runtime furniture & tree obstacles
    def read_rows(name):
        p = os.path.join(ROUTE_DIR, name)
        if not os.path.exists(p):
            return []
        with open(p, encoding="utf-8") as f:
            return [[float(x) for x in row] for row in csv.reader(f) if row]

    exist_trees = []
    lt = read_rows("local-trees.csv")
    for r in lt:
        if len(r) >= 2:
            _, _, d, _, _ = circ.project(np.array([[r[0], r[1]]]))
            if d[0] >= 9.5:
                exist_trees.append((r[0], r[1]))
    pinf = read_rows("pavement-infill.csv")
    for r in pinf:
        if len(r) < 6:
            continue
        p = np.array([[r[0], r[1]]])
        if r[4] > 0.5:
            # approximate crown clearance check from main code (halfwidth + crown ~2.6 + .8)
            _, s, d, _, _ = circ.project(p)
            if d[0] >= float(circ.half_width(s)[0]) + 3.4:
                exist_trees.append((r[0], r[1]))
    exist_bench = []
    for r in read_rows("local-seats.csv"):
        if circ.clear_carriageway(np.array([[r[0], r[1]]]), 4.5)[0]:
            exist_bench.append((r[0], r[1]))
    for r in pinf:
        if len(r) >= 5 and r[4] < 0.5:
            if circ.clear_carriageway(np.array([[r[0], r[1]]]), 2.8)[0]:
                exist_bench.append((r[0], r[1]))
    tree_pts = np.array(exist_trees) if exist_trees else np.zeros((0, 2))
    tree_tree = cKDTree(tree_pts) if len(tree_pts) else None
    bench_pts = np.array(exist_bench) if exist_bench else np.zeros((0, 2))
    bench_tree = cKDTree(bench_pts) if len(bench_pts) else None

    # Existing pole positions from BuildFixtures (every 36 m alternating sides at hw+1.35)
    exist_poles = []
    for s in np.arange(0, LENGTH, 36.0):
        if circ.near_structure(s, 0.0)[0] or circ.tunnel_or_approach(s)[0]:
            continue
        i = int(s / (LENGTH / circ.n)) % circ.n
        pos = circ.centres[i]
        nxt = circ.centres[(i + 1) % circ.n]
        tan = (nxt - pos) / max(np.linalg.norm(nxt - pos), 1e-6)
        right = np.array([tan[1], -tan[0]])
        side = 1 if (len(exist_poles) % 2 == 0) else -1
        off = float(circ.half_width(s)[0]) + 1.35
        exist_poles.append(pos + right * side * off)
    exist_pole_arr = np.array(exist_poles)
    exist_pole_tree = cKDTree(exist_pole_arr)

    # Existing StreetNames stations from HarbourPublicSpace (20 signs at hw+2.05 on right side)
    streetname_s = [47, 650, 980, 1376, 1546, 1942, 2380, 2660, 2954, 3840, 4057, 7330, 7826, 8748, 9409, 10445, 11309, 11746, 11974, 13553]
    streetname_pts = []
    for s in streetname_s:
        i = int(s / (LENGTH / circ.n)) % circ.n
        pos = circ.centres[i]
        nxt = circ.centres[(i + 1) % circ.n]
        tan = (nxt - pos) / max(np.linalg.norm(nxt - pos), 1e-6)
        right = np.array([tan[1], -tan[0]])
        streetname_pts.append(pos + right * (float(circ.half_width(s)[0]) + 2.05))
    streetname_arr = np.array(streetname_pts)
    streetname_tree = cKDTree(streetname_arr)

    # Crossings from HarbourVerge zebra stations (keep guardrails clear of crossings)
    crossings = np.array([1256, 1962, 6651, 7060, 7558, 8033], dtype=float)

    # Helper for building footprint overlap (other than a specified own polygon)
    def other_overlap_area(geom, own_poly=None):
        idx = solid_tree.query(geom)
        if len(idx) == 0:
            return 0.0
        geoms = []
        for i in idx:
            p = solid_polys[int(i)]
            if own_poly is not None and p is own_poly:
                continue
            # fast bbox check already in STRtree; only intersect those intersecting geom
            if p.intersects(geom):
                geoms.append(p)
        if not geoms:
            return 0.0
        return unary_union(geoms).intersection(geom).area

    def min_building_dist(xz):
        idx = solid_tree.query(box(xz[0] - 15, xz[1] - 15, xz[0] + 15, xz[1] + 15))
        pt = Point(xz[0], xz[1])
        best = 15.0
        for i in idx:
            best = min(best, solid_polys[int(i)].distance(pt))
        return best


    def merged_runs(poly):
        """Merge adjacent nearly-collinear exterior ring segments into straight wall runs."""
        coords = list(poly.exterior.coords)[:-1]
        n = len(coords)
        if n < 3:
            return []
        raw = []
        for j in range(n):
            ax, az = coords[j]
            bx, bz = coords[(j + 1) % n]
            ex, ez = bx - ax, bz - az
            L = math.hypot(ex, ez)
            if L < 0.25:
                continue
            raw.append([ax, az, bx, bz, ex / L, ez / L, L])
        if len(raw) < 3:
            return []
        # find a start that is a direction break
        start = 0
        for i in range(len(raw)):
            prev = raw[i - 1]
            cur = raw[i]
            if prev[4] * cur[4] + prev[5] * cur[5] < 0.996:
                start = i
                break
        ordered = raw[start:] + raw[:start]
        runs = []
        cur = list(ordered[0])
        for seg in ordered[1:]:
            dot = cur[4] * seg[4] + cur[5] * seg[5]
            # perpendicular offset of seg start from current run line
            dev = abs((seg[0] - cur[0]) * (-cur[5]) + (seg[1] - cur[1]) * cur[4])
            if dot > 0.995 and dev < 0.24:
                ex, ez = seg[2] - cur[0], seg[3] - cur[1]
                L = math.hypot(ex, ez)
                cur[2], cur[3] = seg[2], seg[3]
                cur[4], cur[5] = ex / L, ez / L
                cur[6] = L
            else:
                runs.append(cur)
                cur = list(seg)
        runs.append(cur)
        out = []
        for r in runs:
            ax, az, bx, bz = r[0], r[1], r[2], r[3]
            L = math.hypot(bx - ax, bz - az)
            if L >= 3.6:
                ux, uz = (bx - ax) / L, (bz - az) / L
                nx, nz = uz, -ux
                out.append((ax, az, bx, bz, ux, uz, nx, nz, L))
        return out

    def street_sightline(px, pz, nx, nz):
        """2D ray from shop front to two kerb-side road points must not cross other buildings."""
        q, s, d, _, _ = circ.project(np.array([[px, pz]]))
        front = (px + nx * 0.75, pz + nz * 0.75)
        rq = q[0]
        # check nearest route point and +-14m ahead point
        s0 = float(s[0])
        targets = []
        for ds in (-12.0, 12.0):
            ss = (s0 + ds) % LENGTH
            ii = int(ss / (LENGTH / circ.n)) % circ.n
            targets.append(circ.centres[ii])
        targets.append(rq)
        checked = 0
        for tgt in targets:
            ln = LineString([front, (float(tgt[0]), float(tgt[1]))])
            if ln.length < 6.0:
                continue
            idx = solid_tree.query(ln)
            blocked_len = 0.0
            for k in idx:
                poly2 = solid_polys[int(k)]
                # ignore small crossing right next to shopfront? any building other than tiny overlap blocks view
                inter = ln.intersection(poly2)
                if inter.is_empty:
                    continue
                # measure segment length of intersection
                if inter.geom_type == 'LineString':
                    blocked_len += inter.length
                elif inter.geom_type == 'MultiLineString':
                    blocked_len += sum(g.length for g in inter.geoms)
                else:
                    # polygon overlap area -> conservative block if area>1
                    if inter.area > 0.5:
                        blocked_len += 3.0
            # self building wall thickness behind front is at most ~0.8m (front at +0.75 outside wall)
            if blocked_len > 3.5:
                return False
            checked += 1
            if checked >= 2:
                break
        return True

    # ---------------- Generate candidate shop bays ----------------
    raw_cands = []
    # 1) KHK2 non-convex cross-section exterior runs with raw triangle ray backing at two heights
    for pi, (poly, bot, top, hgt) in enumerate(part_foots):
        for (ax, az, bx, bz, ux, uz, nx, nz, L) in merged_runs(poly):
            mx, mz = (ax + bx) * 0.5, (az + bz) * 0.5
            if poly.contains(Point(mx + nx * 0.45, mz + nz * 0.45)) or not poly.contains(Point(mx - nx * 0.45, mz - nz * 0.45)):
                continue
            nb = max(1, int(round(L / 4.3)))
            step = L / nb
            if step < 3.55:
                continue
            w = min(5.0, max(3.3, round((step - 0.14) * 10.0) / 10.0))
            for k in range(nb):
                t = (k + 0.5) / nb
                px, pz = ax + (bx - ax) * t, az + (bz - az) * t
                flat = True
                for f in (-0.48, -0.24, 0.0, 0.24, 0.48):
                    sx, sz = px + ux * w * f, pz + uz * w * f
                    if poly.contains(Point(sx + nx * 0.40, sz + nz * 0.40)) or not poly.contains(Point(sx - nx * 0.16, sz - nz * 0.16)):
                        flat = False
                        break
                    ox, oz = sx + nx * 1.8, sz + nz * 1.8
                    hd_lo = ray_wall_dist(ox, oz, -nx, -nz, ray_lo, 2.45)
                    if hd_lo is None or hd_lo < 1.30 or hd_lo > 2.30:
                        flat = False
                        break
                    hd_hi = ray_wall_dist(ox, oz, -nx, -nz, ray_hi, 2.45)
                    if hd_hi is None or hd_hi < 1.30 or hd_hi > 2.30:
                        flat = False
                        break
                if not flat:
                    continue
                hwid = w * 0.5 + 0.10
                pts_mod = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.70, pz + uz * hwid + nz * 0.70),
                           (px - ux * hwid + nx * 0.70, pz - uz * hwid + nz * 0.70)]
                pts_awn = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 2.15, pz + uz * hwid + nz * 2.15),
                           (px - ux * hwid + nx * 2.15, pz - uz * hwid + nz * 2.15)]
                rmod, rawn = Polygon(pts_mod), Polygon(pts_awn)
                if other_overlap_area(rmod, poly) > 0.06 or other_overlap_area(rawn, poly) > 0.18:
                    continue
                check_pts = np.array([(px - ux * hwid + nx * 2.1, pz - uz * hwid + nz * 2.1),
                                      (px + ux * hwid + nx * 2.1, pz + uz * hwid + nz * 2.1),
                                      (px - ux * hwid + nx * 0.6, pz - uz * hwid + nz * 0.6),
                                      (px + ux * hwid + nx * 0.6, pz + uz * hwid + nz * 0.6)])
                q, s, d, _, ry = circ.project(np.array([[px, pz]]))
                st0 = float(s[0])
                if d[0] < 9.8 or d[0] > 52.0:
                    continue
                if circ.near_structure(st0)[0] or circ.tunnel_or_approach(st0)[0]:
                    continue
                if not (4.4 <= float(ry[0]) <= 5.5):
                    continue
                if not circ.clear_carriageway(check_pts[:2], 1.25).all() or not circ.clear_carriageway(check_pts[2:], 2.15).all():
                    continue
                tor = q[0] - np.array([px, pz])
                tor /= (np.linalg.norm(tor) + 1e-9)
                facing = nx * tor[0] + nz * tor[1]
                if facing < 0.28:
                    continue
                if not street_sightline(px, pz, nx, nz):
                    continue
                quality = (1.0 - abs(d[0] - 21.0) / 50.0) + facing * 0.55 + min(1.0, (hgt - 7.0) / 25.0) * 0.22 + 0.14
                raw_cands.append(dict(x=px, z=pz, nx=nx, nz=nz, ux=ux, uz=uz, w=w, s=st0, src=0,
                                      edgeL=L, hgt=hgt, facing=facing, dist=float(d[0]), quality=quality, poly=poly))

    # 2) HKD1 exact ring ground-floor bays (extruded walls from Ground=4.78 to Ground+height)
    for (bi, h, st_h, poly) in hkd_local:
        for (ax, az, bx, bz, ux, uz, nx, nz, L) in merged_runs(poly):
            nb = max(1, int(round(L / 4.3)))
            step = L / nb
            if step < 3.55:
                continue
            w = min(5.0, max(3.3, round((step - 0.14) * 10.0) / 10.0))
            for k in range(nb):
                t = (k + 0.5) / nb
                px, pz = ax + (bx - ax) * t, az + (bz - az) * t
                # flatness on exact ring polygon
                okflat = True
                for f in (-0.48, 0.0, 0.48):
                    sx, sz = px + ux * w * f, pz + uz * w * f
                    if poly.contains(Point(sx + nx * 0.4, sz + nz * 0.4)) or not poly.contains(Point(sx - nx * 0.16, sz - nz * 0.16)):
                        okflat = False
                        break
                if not okflat:
                    continue
                hwid = w * 0.5 + 0.10
                pts_mod = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.70, pz + uz * hwid + nz * 0.70),
                           (px - ux * hwid + nx * 0.70, pz - uz * hwid + nz * 0.70)]
                pts_awn = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                           (px + ux * hwid + nx * 2.15, pz + uz * hwid + nz * 2.15),
                           (px - ux * hwid + nx * 2.15, pz - uz * hwid + nz * 2.15)]
                rmod, rawn = Polygon(pts_mod), Polygon(pts_awn)
                if other_overlap_area(rmod, poly) > 0.06 or other_overlap_area(rawn, poly) > 0.18:
                    continue
                check_pts = np.array([(px - ux * hwid + nx * 2.1, pz - uz * hwid + nz * 2.1),
                                      (px + ux * hwid + nx * 2.1, pz + uz * hwid + nz * 2.1),
                                      (px - ux * hwid + nx * 0.6, pz - uz * hwid + nz * 0.6),
                                      (px + ux * hwid + nx * 0.6, pz + uz * hwid + nz * 0.6)])
                q, s, d, _, ry = circ.project(np.array([[px, pz]]))
                st0 = float(s[0])
                if d[0] < 9.8 or d[0] > 50.0:
                    continue
                if circ.near_structure(st0)[0] or circ.tunnel_or_approach(st0)[0]:
                    continue
                if not (4.4 <= float(ry[0]) <= 5.5):
                    continue
                if not circ.clear_carriageway(check_pts[:2], 1.25).all() or not circ.clear_carriageway(check_pts[2:], 2.15).all():
                    continue
                tor = q[0] - np.array([px, pz])
                tor /= (np.linalg.norm(tor) + 1e-9)
                facing = nx * tor[0] + nz * tor[1]
                if facing < 0.38:
                    continue
                if not street_sightline(px, pz, nx, nz):
                    continue
                quality = (1.0 - abs(d[0] - 21.0) / 50.0) + facing * 0.55 + min(1.0, (h - 8.0) / 25.0) * 0.22
                raw_cands.append(dict(x=px, z=pz, nx=nx, nz=nz, ux=ux, uz=uz, w=w, s=st0, src=1,
                                      edgeL=L, hgt=h, facing=facing, dist=float(d[0]), quality=quality, poly=poly))

    # 3) Direct wall-triangle bays (open-shell safe, anchored exactly onto wall slice plane)
    # sort by route station then position so dedup key order is deterministic
    wall_seeds.sort(key=lambda w: (w[4], w[0], w[2], w[3]))
    ws_bucket = {}
    for (sx0, sz0, nx0, nz0, s0w, span0) in wall_seeds:
        # orient normal toward road
        q, s, d, _, _ = circ.project(np.array([[sx0, sz0]]))
        st0 = float(s[0])
        tor = q[0] - np.array([sx0, sz0])
        tor /= (np.linalg.norm(tor) + 1e-9)
        nx, nz = nx0, nz0
        if nx * tor[0] + nz * tor[1] < 0:
            nx, nz = -nx, -nz
        facing = nx * tor[0] + nz * tor[1]
        if facing < 0.30:
            continue
        if circ.near_structure(st0)[0] or circ.tunnel_or_approach(st0)[0]:
            continue
        # bucket for seeds separated by ~3.3m so we don't test 50 overlapping seed points
        bkey = (int(sx0 / 3.3), int(sz0 / 3.3), round(nx * 2), round(nz * 2))
        if bkey in ws_bucket:
            continue
        ws_bucket[bkey] = True
        ux, uz = nz, -nx  # right vector r = Up x n = (nz, -nx)
        # measure exact wall offset using centre ray from sx0 + n*1.6
        ox, oz = sx0 + nx * 1.6, sz0 + nz * 1.6
        h0_lo = ray_wall_dist(ox, oz, -nx, -nz, ray_lo, 2.5)
        h0_hi = ray_wall_dist(ox, oz, -nx, -nz, ray_hi, 2.5)
        if h0_lo is None or h0_hi is None:
            continue
        if not (0.9 <= h0_lo <= 2.3 and 0.9 <= h0_hi <= 2.3):
            continue
        d_wall = 1.6 - h0_lo  # signed offset from seed to wall plane along n
        if abs(d_wall) > 0.75:
            continue
        px, pz = sx0 + nx * d_wall, sz0 + nz * d_wall
        # choose widest width that fits flat wall & clear bays
        for w in (4.6, 4.2, 3.8, 3.4):
            flat = True
            for f in (-0.48, -0.24, 0.0, 0.24, 0.48):
                bx2, bz2 = px + ux * w * f, pz + uz * w * f
                # point 0.25m outside wall must be outside ALL solid building footprints
                pout = Point(bx2 + nx * 0.25, bz2 + nz * 0.25)
                covers = False
                for ci in solid_tree.query(pout):
                    if solid_polys[int(ci)].covers(pout):
                        covers = True
                        break
                if covers:
                    flat = False
                    break
                rxo, rzo = bx2 + nx * 1.6, bz2 + nz * 1.6
                hl = ray_wall_dist(rxo, rzo, -nx, -nz, ray_lo, 2.45)
                if hl is None or abs((1.6 - hl) - d_wall) > 0.34:
                    flat = False
                    break
                hh = ray_wall_dist(rxo, rzo, -nx, -nz, ray_hi, 2.45)
                if hh is None or abs((1.6 - hh) - d_wall) > 0.34:
                    flat = False
                    break
            if not flat:
                continue
            hwid = w * 0.5 + 0.10
            pts_mod = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                       (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                       (px + ux * hwid + nx * 0.70, pz + uz * hwid + nz * 0.70),
                       (px - ux * hwid + nx * 0.70, pz - uz * hwid + nz * 0.70)]
            pts_awn = [(px - ux * hwid + nx * 0.02, pz - uz * hwid + nz * 0.02),
                       (px + ux * hwid + nx * 0.02, pz + uz * hwid + nz * 0.02),
                       (px + ux * hwid + nx * 2.15, pz + uz * hwid + nz * 2.15),
                       (px - ux * hwid + nx * 2.15, pz - uz * hwid + nz * 2.15)]
            rmod, rawn = Polygon(pts_mod), Polygon(pts_awn)
            if other_overlap_area(rmod, None) > 0.06 or other_overlap_area(rawn, None) > 0.18:
                continue
            check_pts = np.array([(px - ux * hwid + nx * 2.1, pz - uz * hwid + nz * 2.1),
                                  (px + ux * hwid + nx * 2.1, pz + uz * hwid + nz * 2.1),
                                  (px - ux * hwid + nx * 0.6, pz - uz * hwid + nz * 0.6),
                                  (px + ux * hwid + nx * 0.6, pz + uz * hwid + nz * 0.6)])
            if not circ.clear_carriageway(check_pts[:2], 1.25).all() or not circ.clear_carriageway(check_pts[2:], 2.15).all():
                continue
            if not (4.4 <= float(circ.deck_height(st0)[0]) <= 5.5):
                continue
            if not street_sightline(px, pz, nx, nz):
                continue
            quality = (1.0 - abs(d[0] - 21.0) / 50.0) + facing * 0.55 + 0.18
            raw_cands.append(dict(x=px, z=pz, nx=nx, nz=nz, ux=ux, uz=uz, w=w, s=st0, src=2,
                                  edgeL=max(span0, w), hgt=12.0, facing=facing, dist=float(d[0]), quality=quality, poly=None))
            break

    print(f"[curbside] raw bay candidates={len(raw_cands)} ({time.time()-T0:.1f}s)", flush=True)

    # Greedy non-overlapping bay selection sorted by quality
    raw_cands.sort(key=lambda c: -c["quality"])
    bay_grid = {}
    selected_bays = []
    for c in raw_cands:
        x, z, nx, nz, ux, uz, w = c["x"], c["z"], c["nx"], c["nz"], c["ux"], c["uz"], c["w"]
        hwid = w * 0.5 - 0.04
        pts = [(x - ux * hwid + nx * 0.02, z - uz * hwid + nz * 0.02),
               (x + ux * hwid + nx * 0.02, z + uz * hwid + nz * 0.02),
               (x + ux * hwid + nx * 0.66, z + uz * hwid + nz * 0.66),
               (x - ux * hwid + nx * 0.66, z - uz * hwid + nz * 0.66)]
        rect = Polygon(pts)
        cx, cz = int(x / 8), int(z / 8)
        close = False
        for ox in range(-2, 3):
            for oz in range(-2, 3):
                for ob in bay_grid.get((cx + ox, cz + oz), ()):
                    if ob[1].intersection(rect).area > 0.015:
                        close = True
                        break
                    if math.hypot(x - ob[0].x, z - ob[0].y) < 3.2:
                        close = True
                        break
                if close:
                    break
            if close:
                break
        if close:
            continue
        key = (int(x / 6), int(z / 6))
        bay_grid.setdefault(key, []).append((Point(x, z), rect))
        selected_bays.append(c)

    # Assign shop/lobby/shutter/service categories with rolling target mix per region
    def targets_for(s):
        if (s < 3300) or (s > 20200):
            return [0.46, 0.14, 0.24, 0.11, 0.05]  # Central: more office lobbies
        if 7600 <= s <= 14600:
            return [0.54, 0.20, 0.14, 0.09, 0.03]  # Kowloon retail dense
        return [0.50, 0.16, 0.20, 0.10, 0.04]

    selected_bays.sort(key=lambda c: (c["s"], c["x"], c["z"]))
    counts_by_region = collections.defaultdict(lambda: [0, 0, 0, 0, 0])
    final_shops = []
    for idx, c in enumerate(selected_bays):
        st0 = c["s"]
        reg = 0 if (st0 < 3300 or st0 > 20200) else (1 if 7600 <= st0 <= 14600 else 2)
        tgt = targets_for(st0)
        tot = sum(counts_by_region[reg]) + 1
        rng = (int(abs(math.sin(c["x"] * 12.9898 + c["z"] * 78.233 + st0) * 43758.5453)) % 10000) / 10000.0
        best_kind, best_cost = 0, 1e9
        for k in range(5):
            cur = counts_by_region[reg][k]
            # favour matching target share + small deterministic noise for variety
            share_after = (cur + 1) / tot
            cost = share_after - tgt[k] + (rng - 0.5) * 0.10
            # avoid 3 consecutive same non-shop kind on same block
            if k in (2, 3, 4) and len(final_shops) >= 2:
                last2 = final_shops[-2:]
                if all(abs(o["s"] - st0) < 16 and o["kind"] == k for o in last2):
                    cost += 0.35
            if cost < best_cost:
                best_cost, best_kind = cost, k
        kind = best_kind
        counts_by_region[reg][kind] += 1
        h = int(abs(math.sin(c["x"] * 0.73 + c["z"] * 1.31) * 100000.0))
        variant = h % 6
        brand = (h // 7 + int(st0)) % 14
        c["kind"] = kind
        c["variant"] = variant
        c["brand"] = brand
        final_shops.append(c)

    # Restore spatial order grouping for friendly CSV output sorted by station
    final_shops.sort(key=lambda c: c["s"])
    shop_csv_path = os.path.join(args.out_dir, "curbside-shops.csv")
    with open(shop_csv_path, "w", newline="", encoding="utf-8") as f:
        for c in final_shops:
            f.write(f"{c['kind']},{c['s']:.2f},{c['x']:.3f},{c['z']:.3f},{c['nx']:.5f},{c['nz']:.5f},{c['w']:.2f},{c['brand']},{c['variant']}\n")

    kind_counts = collections.Counter(c["kind"] for c in final_shops)
    print("[curbside] shops per 1000m:", sorted(collections.Counter(int(c["s"]//1000) for c in final_shops).items()), flush=True)
    print(f"[curbside] selected shops={len(final_shops)} kinds={dict(sorted(kind_counts.items()))} src_counts={collections.Counter(c['src'] for c in final_shops)}", flush=True)

    # ---------------- Curbside props and open-space pocket plazas ----------------
    props = []  # (kind, s, x, z, nx, nz, a, b, variant, seed)
    prop_occ = SpatialHash(cell=4.0)  # occupied footprint radii
    # Pre-populate with existing trees, benches, poles, street-name poles so nothing overlaps
    for (tx, tz) in exist_trees:
        prop_occ.add(tx, tz, 2.2, kind=900)
    for (bx, bz) in exist_bench:
        prop_occ.add(bx, bz, 1.6, kind=901)
    for (px, pz) in exist_poles:
        prop_occ.add(px, pz, 0.7, kind=902)

    shop_rects = []
    shop_centres_arr = []
    for c in final_shops:
        x, z, nx, nz, ux, uz, w = c["x"], c["z"], c["nx"], c["nz"], c["ux"], c["uz"], c["w"]
        pts = [(x - ux * w * 0.5 - nx * 0.1, z - uz * w * 0.5 - nz * 0.1),
               (x + ux * w * 0.5 - nx * 0.1, z + uz * w * 0.5 - nz * 0.1),
               (x + ux * w * 0.5 + nx * 2.2, z + uz * w * 0.5 + nz * 2.2),
               (x - ux * w * 0.5 + nx * 2.2, z - uz * w * 0.5 + nz * 2.2)]
        shop_rects.append(Polygon(pts))
        shop_centres_arr.append((x, z, w, nx, nz))
    shop_tree = STRtree(shop_rects)
    shop_cent_kd = cKDTree(np.array([(x, z) for x, z, _, _, _ in shop_centres_arr])) if shop_centres_arr else None

    def far_from_shop_signs(x, z, clear_d=5.5):
        pt = Point(x, z)
        for qi in shop_tree.query(box(x - clear_d - 1, z - clear_d - 1, x + clear_d + 1, z + clear_d + 1)):
            if shop_rects[int(qi)].distance(pt) < clear_d:
                return False
        return True

    def far_from_shop_door(x, z, extra=1.5):
        """Ensure pole/kiosk/bin never blocks a shopfront entrance bay."""
        if shop_cent_kd is None:
            return True
        ids = shop_cent_kd.query_ball_point([x, z], 9.0)
        for i in ids:
            sx, sz, w, snx, snz = shop_centres_arr[i]
            # approximate distance in front of shop facade: if within shop width + extra along tangent and <3m out from wall
            dx, dz = x - sx, z - sz
            front_d = dx * snx + dz * snz
            side_d = abs(-dx * snz + dz * snx)
            if front_d > -0.5 and front_d < 3.2 and side_d < w * 0.5 + extra:
                return False
        return True

    def ground_prop_ok(x, z, nx, nz, r, margin, need_land=True, min_bldg=1.2, min_asphalt=1.0, check_door=True):
        if not circ.clear_carriageway(np.array([[x, z]]), margin)[0]:
            return False
        _, s, _, _, ry = circ.project(np.array([[x, z]]))
        st0 = float(s[0])
        if circ.near_structure(st0)[0] or circ.tunnel_or_approach(st0)[0]:
            return False
        if not (4.4 <= float(ry[0]) <= 5.5):
            return False
        if min_building_dist((x, z)) < min_bldg:
            return False
        # sample points on footprint circle for land/asphalt check
        angs = np.linspace(0, math.tau, 8, endpoint=False)
        pts = np.array([[x + math.cos(a) * r * 0.8, z + math.sin(a) * r * 0.8] for a in angs] + [[x, z]])
        for px, pz in pts:
            if need_land and not mask_at(land_hard, px, pz):
                return False
            ix, iz = int(round(px - minx)), int(round(pz - minz))
            if ix < 0 or iz < 0 or ix >= dist_asphalt.shape[1] or iz >= dist_asphalt.shape[0]:
                return False
            if dist_asphalt[iz, ix] < min_asphalt:
                return False
        if check_door and not far_from_shop_door(x, z, max(0.8, r - 0.6)):
            return False
        return True

    def route_frame(s):
        i = int(round(s / (LENGTH / circ.n))) % circ.n
        pos = circ.centres[i]
        nxt = circ.centres[(i + 1) % circ.n]
        tan = (nxt - pos) / max(np.linalg.norm(nxt - pos), 1e-6)
        right = np.array([tan[1], -tan[0]])
        return pos, tan, right

    # 1) Bus shelters (kind 0) along commercial corridors, parallel to kerb, opening toward road
    bus_shelters = []
    candidate_s = np.arange(120, LENGTH - 120, 24.0)
    last_shelter_side_s = {1: -1000.0, -1: -1000.0}
    for s0 in candidate_s:
        in_commercial = (0 <= s0 <= 3350) or (3500 <= s0 <= 4850) or (7600 <= s0 <= 14600) or (20250 <= s0 <= 21000)
        if not in_commercial:
            continue
        side = 1 if int(s0 // 240) % 2 == 0 else -1
        if s0 - last_shelter_side_s[side] < 155.0:
            continue
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        # try lateral offsets along outer pavement band
        placed_one = False
        for lat_off in (hw + 5.6, hw + 6.4, hw + 7.4, hw + 8.6):
            cx, cz = pos + right * side * lat_off
            nx, nz = -right[0] * side, -right[1] * side  # front faces road
            r = np.array([nz, -nx])  # local right = Up x n
            # shelter length 6.8 along r, depth 1.9 along n
            corners = np.array([
                [cx - r[0] * 3.4 - nx * 0.95, cz - r[1] * 3.4 - nz * 0.95],
                [cx + r[0] * 3.4 - nx * 0.95, cz + r[1] * 3.4 - nz * 0.95],
                [cx + r[0] * 3.4 + nx * 0.95, cz + r[1] * 3.4 + nz * 0.95],
                [cx - r[0] * 3.4 + nx * 0.95, cz - r[1] * 3.4 + nz * 0.95],
            ])
            if not circ.clear_carriageway(corners, 3.6).all():
                continue
            ok = True
            for px, pz in corners:
                if not mask_at(land_hard, px, pz):
                    ok = False
                    break
                ix, iz = int(round(px - minx)), int(round(pz - minz))
                if dist_asphalt[iz, ix] < 1.1:
                    ok = False
                    break
            if not ok or min_building_dist((cx, cz)) < 2.8:
                continue
            if not prop_occ.free(cx, cz, 3.8, min_gap=1.2):
                continue
            if streetname_tree.query([cx, cz])[0] < 6.0:
                continue
            if exist_pole_tree.query([cx, cz])[0] < 3.6:
                continue
            # also check tree clear of crown above shelter roof
            if tree_tree is not None and tree_tree.query([cx, cz])[0] < 6.0:
                continue
            variant = len(bus_shelters) % 4
            props.append((0, float(s0), cx, cz, nx, nz, 6.8, 1.9, variant, len(bus_shelters)))
            prop_occ.add(cx, cz, 3.6, kind=0)
            # reserve footprint rectangle against later poles (add two endpoint circles)
            prop_occ.add(cx - r[0] * 2.2, cz - r[1] * 2.2, 1.6, kind=0)
            prop_occ.add(cx + r[0] * 2.2, cz + r[1] * 2.2, 1.6, kind=0)
            last_shelter_side_s[side] = s0
            bus_shelters.append((cx, cz, nx, nz, r[0], r[1], s0))
            placed_one = True
            # add two bus stop flags near the shelter ends (front kerb side)
            for end_sign in (-1, 1):
                fx = cx + r[0] * (end_sign * 4.45) + nx * 0.45
                fz = cz + r[1] * (end_sign * 4.45) + nz * 0.45
                if ground_prop_ok(fx, fz, nx, nz, 0.35, 3.4, True, 1.5, 1.1, False) and prop_occ.free(fx, fz, 0.45, 0.4):
                    fnx, fnz = -tan[0], -tan[1]  # flag faces oncoming bus/traffic along tangent
                    props.append((1, float(s0), fx, fz, fnx, fnz, 1.0, 1.0, variant % 4, 1 if end_sign < 0 else 2))
                    prop_occ.add(fx, fz, 0.45, kind=1)
            break

    # 2) Standalone bus/minibus flag poles (kind 1) between shelters
    n_flags = 0
    for s0 in np.arange(80, LENGTH - 80, 135.0):
        for side in (-1, 1):
            pos, tan, right = route_frame(s0)
            hw = float(circ.half_width(s0)[0])
            for lat_off in (hw + 3.8, hw + 4.6, hw + 5.5):
                px, pz = pos + right * side * lat_off
                if not ground_prop_ok(px, pz, nx=0, nz=1, r=0.35, margin=3.4, min_bldg=1.5, min_asphalt=1.1):
                    continue
                if not prop_occ.free(px, pz, 0.45, min_gap=0.9):
                    continue
                if streetname_tree.query([px, pz])[0] < 5.0:
                    continue
                # skip if too close to an existing bus flag on same stretch
                if any(math.hypot(px - p[2], pz - p[3]) < 52 for p in props if p[0] == 1):
                    continue
                v = int(s0 // 135) % 4
                props.append((1, float(s0), px, pz, -tan[0], -tan[1], 1.0, 1.0, v, 0))
                prop_occ.add(px, pz, 0.45, kind=1)
                n_flags += 1
                break

    # 3) T-shaped street name poles + blue direction signs (kind 2)
    n_names = 0
    for s0 in np.arange(200, LENGTH - 180, 172.0):
        if any(abs((s0 - es + LENGTH / 2) % LENGTH - LENGTH / 2) < 26 for es in streetname_s):
            continue
        side = 1 if (n_names % 2 == 0) else -1
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        for lat_off in (hw + 3.4, hw + 4.2, hw + 5.2):
            px, pz = pos + right * side * lat_off
            # face toward road so drivers read the plate
            nx, nz = -right[0] * side, -right[1] * side
            if not ground_prop_ok(px, pz, nx, nz, 0.28, 3.2, True, 1.5, 1.0, True):
                continue
            if not prop_occ.free(px, pz, 0.4, min_gap=0.8):
                continue
            if streetname_tree.query([px, pz])[0] < 8.0:
                continue
            variant = min(7, int(s0 // 2620) % 8)
            if s0 < 2600:
                variant = int(s0 // 325) % 2  # Chater / Des Voeux
            elif s0 < 5000:
                variant = 2 if s0 < 3600 else 5  # Hennessy / Convention
            elif 7600 <= s0 < 12000:
                variant = 3 if s0 > 9800 else 6  # Canton / Salisbury
            elif 12000 <= s0 < 15000:
                variant = 4  # Nathan
            props.append((2, float(s0), px, pz, nx, nz, 1.45, 0.42, variant, int(s0 // 235) % 4))
            prop_occ.add(px, pz, 0.42, kind=2)
            n_names += 1
            break

    # 4) Postboxes (kind 3) and 5) Telephone kiosks (kind 4)
    n_post, n_phone = 0, 0
    for s0 in np.arange(140, LENGTH - 140, 76.0):
        for side in (1, -1) if int(s0) % 2 else (-1, 1):
            pos, tan, right = route_frame(s0)
            hw = float(circ.half_width(s0)[0])
            lat_off = hw + 4.9 + (int(s0) % 3) * 0.8
            px, pz = pos + right * side * lat_off
            nx, nz = -right[0] * side, -right[1] * side  # slot/label faces street pedestrians
            if ground_prop_ok(px, pz, nx, nz, 0.38, 3.1, True, 1.6, 1.1, True) and prop_occ.free(px, pz, 0.45, 1.4):
                props.append((3, float(s0), px, pz, nx, nz, 1.0, 1.0, int(s0) % 2, int(s0) % 4))
                prop_occ.add(px, pz, 0.45, kind=3)
                n_post += 1
                break
    for s0 in np.arange(290, LENGTH - 290, 148.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        side = 1 if int(s0 // 260) % 2 == 0 else -1
        for lat_off in (hw + 5.2, hw + 6.2, hw + 7.4):
            px, pz = pos + right * side * lat_off
            nx, nz = -right[0] * side, -right[1] * side  # booth door faces pavement/road
            if ground_prop_ok(px, pz, nx, nz, 0.75, 3.2, True, 1.65, 1.1, True) and prop_occ.free(px, pz, 0.95, 1.1):
                props.append((4, float(s0), px, pz, nx, nz, 1.15, 1.15, int(s0 // 260) % 2, int(s0) % 5))
                prop_occ.add(px, pz, 0.95, kind=4)
                n_phone += 1
                break

    # 6) Green pedestrian guardrail runs (kind 5) on outer pavement verge, never crossing carriageway or crossings
    n_rail = 0
    run_id = 0
    for side in (1, -1):
        s_cur = 90.0
        while s_cur < LENGTH - 90:
            pos, tan, right = route_frame(s_cur)
            hw = float(circ.half_width(s_cur)[0])
            lat_off = hw + 3.35
            # try start of a run of 3..7 segments spaced 2.45m
            run_len = 3 + int((s_cur * 7) % 5)
            seg_positions = []
            ok_run = True
            for k in range(run_len):
                sk = s_cur + k * 2.45
                pk, tk, rk = route_frame(sk)
                hwk = float(circ.half_width(sk)[0])
                cx, cz = pk + rk * side * (hwk + 3.35)
                # endpoints of 2.4m rail segment along tangent
                e0 = (cx - tk[0] * 1.2, cz - tk[1] * 1.2)
                e1 = (cx + tk[0] * 1.2, cz + tk[1] * 1.2)
                mids = [(cx, cz), e0, e1, (cx - tk[0] * 0.6, cz - tk[1] * 0.6), (cx + tk[0] * 0.6, cz + tk[1] * 0.6)]
                mpts = np.array(mids)
                if not circ.clear_carriageway(mpts, 2.75).all():
                    ok_run = False
                    break
                # avoid road zebra crossings (warped station comparison)
                if np.any(np.abs(np.mod(sk - crossings + LENGTH / 2, LENGTH) - LENGTH / 2) < 22):
                    ok_run = False
                    break
                land_ok = True
                for px, pz in mids:
                    if not mask_at(land_hard, px, pz):
                        land_ok = False
                        break
                    ix, iz = int(round(px - minx)), int(round(pz - minz))
                    if dist_asphalt[iz, ix] < 0.85:
                        land_ok = False
                        break
                if not land_ok or min_building_dist((cx, cz)) < 1.6:
                    ok_run = False
                    break
                # check run clearance against shop fronts and placed props
                if not prop_occ.free(cx, cz, 1.25, min_gap=0.25, kinds={0, 1, 2, 3, 4, 900, 901, 902}):
                    ok_run = False
                    break
                if not far_from_shop_door(cx, cz, 1.2):
                    ok_run = False
                    break
                seg_positions.append((sk, cx, cz, -rk[0] * side, -rk[1] * side, tk[0], tk[1]))
            if ok_run and len(seg_positions) == run_len:
                run_id += 1
                for (sk, cx, cz, nx, nz, tx, tz) in seg_positions:
                    # store nx,nz perpendicular to rail so r = Up x n aligns with tangent tk
                    props.append((5, float(sk), cx, cz, nx, nz, 2.4, 1.08, 0 if run_id % 4 != 0 else 1, run_id))
                    prop_occ.add(cx, cz, 0.55, kind=5)
                    n_rail += 1
                s_cur += run_len * 2.45 + 18.0  # 18m gaps between pedestrian guardrail runs (crossings/entries)
            else:
                s_cur += 9.5

    # 7) Street litter bins (kind 8) + fire hydrants (kind 9) along pavements
    n_bin, n_hyd = 0, 0
    for s0 in np.arange(175, LENGTH - 175, 64.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        for side in ((1, -1) if int(s0) % 3 else (-1, 1)):
            lat_off = hw + 4.2 + (int(s0) % 4) * 0.55
            px, pz = pos + right * side * lat_off
            nx, nz = -right[0] * side, -right[1] * side
            if ground_prop_ok(px, pz, nx, nz, 0.34, 3.0, True, 1.4, 1.05, True) and prop_occ.free(px, pz, 0.42, 4.5):
                props.append((8, float(s0), px, pz, nx, nz, 1.0, 1.0, int(s0) % 3, int(s0) % 7))
                prop_occ.add(px, pz, 0.42, kind=8)
                n_bin += 1
                break
    for s0 in np.arange(380, LENGTH - 380, 112.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        side = -1 if int(s0 // 158) % 2 else 1
        px, pz = pos + right * side * (hw + 3.9)
        nx, nz = -right[0] * side, -right[1] * side
        if ground_prop_ok(px, pz, nx, nz, 0.26, 3.0, True, 1.35, 1.0, True) and prop_occ.free(px, pz, 0.36, 1.2):
            props.append((9, float(s0), px, pz, nx, nz, 1.0, 1.0, int(s0) % 2, int(s0) % 3))
            prop_occ.add(px, pz, 0.38, kind=9)
            n_hyd += 1

    # 8) Pocket plazas / open-space infill on bare grey HongKongPavement ground:
    #    paving colour bands (kind 12), granite planters (kind 7), pocket trees (kind 10),
    #    benches (kind 11), low plaza lamps (kind 6), litter bins (kind 8).
    n_pave, n_planter, n_tree, n_pbench, n_plamp = 0, 0, 0, 0, 0
    # Candidate open centres sampled every 7m on bare ground within 62m of route
    grid_pts = []
    for gx in np.arange(minx + 4, maxx - 4, 7.0):
        for gz in np.arange(minz + 4, maxz - 4, 7.0):
            if not mask_at(land_hard, gx, gz):
                continue
            # check 4.5m radius disc is hard paved land (open lot, not narrow strip)
            ok = True
            for a in np.linspace(0, math.tau, 8, endpoint=False):
                if not mask_at(land_hard, gx + math.cos(a) * 4.5, gz + math.sin(a) * 4.5):
                    ok = False
                    break
            if not ok:
                continue
            _, s, d, _, ry = circ.project(np.array([[gx, gz]]))
            if d[0] > 68.0 or d[0] < 12.0 or circ.near_structure(s[0])[0] or circ.tunnel_or_approach(s[0])[0]:
                continue
            if not (4.4 <= float(ry[0]) <= 5.5):
                continue
            grid_pts.append((gx, gz, float(s[0]), float(d[0])))

    # Deterministic shuffle-ish order sorted by station then hash
    grid_pts.sort(key=lambda g: (g[2], math.sin(g[0] * 0.31 + g[1] * 0.17)))
    pocket_hash = SpatialHash(cell=12.0)
    pocket_count = 0
    for gx, gz, s0, d0 in grid_pts:
        # place pocket cluster only every ~28m so clusters feel designed with breathing room
        if not pocket_hash.free(gx, gz, 13.5, min_gap=2.0):
            continue
        # verify not near existing trees or buildings inside inner 5m core
        if tree_tree is not None and tree_tree.query([gx, gz])[0] < 7.5:
            continue
        if min_building_dist((gx, gz)) < 4.2:
            continue
        # add paving tiles (4x4m squares of warm stone / granite with darker border band, variant 0/1)
        placed_tiles = 0
        for ox in np.arange(-8, 9, 4.0):
            for oz in np.arange(-8, 9, 4.0):
                tx, tz = gx + ox, gz + oz
                # 4 corners + center bare ground & clear of carriageway margin 3.0
                cpts = np.array([[tx - 1.9, tz - 1.9], [tx + 1.9, tz - 1.9], [tx + 1.9, tz + 1.9], [tx - 1.9, tz + 1.9]])
                if not circ.clear_carriageway(cpts, 3.0).all():
                    continue
                if all(mask_at(walk_mask, px, pz) for px, pz in cpts) and mask_at(walk_mask, tx, tz):
                    var = 4 + (0 if ((int(ox) + int(oz)) % 8 == 0) else 1)  # walk-surface tile at y=4.986
                    props.append((12, s0, tx, tz, 0.0, 1.0, 3.95, 3.95, var, 0))
                    placed_tiles += 1
                    n_pave += 1
                elif all(mask_at(bare_ground, px, pz) for px, pz in cpts) and mask_at(bare_ground, tx, tz):
                    var = 0 if ((int(ox) + int(oz)) % 8 == 0) else 1  # bare 4.78 ground tile at y=4.795
                    props.append((12, s0, tx, tz, 0.0, 1.0, 3.95, 3.95, var, 0))
                    placed_tiles += 1
                    n_pave += 1
        if placed_tiles < 3:
            continue
        pocket_hash.add(gx, gz, 13.5)
        pocket_count += 1

        # local axes aligned with route tangent so benches face a coherent direction
        pos, tan, right = route_frame(s0)
        # Pocket tree (kind 10) at center on 60% of pockets (or 2 trees on larger plazas)
        want_tree = (pocket_count % 5 in (0, 1, 2))
        tree_here = False
        if want_tree:
            tx, tz = gx, gz
            if ground_prop_ok(tx, tz, tan[0], tan[1], 0.9, 4.6, False, 4.5, 1.2, False) and prop_occ.free(tx, tz, 1.0, 1.5) and far_from_shop_signs(tx, tz, 5.8) and all(math.hypot(tx-p[2], tz-p[3]) > 11.0 for p in props if p[0] == 10):
                if tree_tree is None or tree_tree.query([tx, tz])[0] > 9.5:
                    th = 6.4 + (pocket_count % 5) * 0.28
                    props.append((10, s0, tx, tz, tan[0], tan[1], th, 0.95, pocket_count % 3, pocket_count))
                    prop_occ.add(tx, tz, 1.0, kind=10)
                    n_tree += 1
                    tree_here = True
                    # 2 benches facing the tree from either side (on our new paving apron)
                    for bs in (-1, 1):
                        bx, bz = gx + right[0] * bs * 2.95, gz + right[1] * bs * 2.95
                        nx, nz = -right[0] * bs, -right[1] * bs
                        if ground_prop_ok(bx, bz, nx, nz, 0.8, 3.5, False, 2.0, 1.0, False) and prop_occ.free(bx, bz, 1.05, 0.3):
                            props.append((11, s0, bx, bz, nx, nz, 2.2, 0.75, pocket_count % 2, pocket_count + bs))
                            prop_occ.add(bx, bz, 1.15, kind=11)
                            n_pbench += 1
        # Planters flanking pocket (kind 7)
        for ps in ((-1, 1) if pocket_count % 2 == 0 else ()):
            px, pz = gx + tan[0] * ps * 5.2, gz + tan[1] * ps * 5.2
            nx, nz = tan[0], tan[1]
            if ground_prop_ok(px, pz, nx, nz, 0.95, 3.4, False, 2.0, 1.1, False) and prop_occ.free(px, pz, 1.15, 1.2):
                props.append((7, s0, px, pz, nx, nz, 2.4, 0.95, (pocket_count + ps) % 3, pocket_count + ps))
                prop_occ.add(px, pz, 1.15, kind=7)
                n_planter += 1
        # If no central tree, still add a pair of benches in plaza
        if not tree_here and pocket_count % 2 == 0:
            bx, bz = gx + right[0] * 2.4, gz + right[1] * 2.4
            nx, nz = -right[0], -right[1]
            if ground_prop_ok(bx, bz, nx, nz, 0.85, 3.6, False, 2.0, 1.1, False) and prop_occ.free(bx, bz, 1.15, 0.6):
                props.append((11, s0, bx, bz, nx, nz, 2.2, 0.75, pocket_count % 2, pocket_count))
                prop_occ.add(bx, bz, 1.15, kind=11)
                n_pbench += 1
        # Plaza lantern on ~45% of pockets (spaced out)
        if pocket_count % 5 in (0, 2):
            lx, lz = gx + tan[0] * 3.2 + right[0] * 3.4, gz + tan[1] * 3.2 + right[1] * 3.4
            if ground_prop_ok(lx, lz, right[0], right[1], 0.25, 4.2, False, 3.0, 1.2, False) and prop_occ.free(lx, lz, 0.4, 1.5):
                props.append((6, s0, lx, lz, right[0], right[1], 1.0, 1.0, pocket_count % 2, pocket_count))
                prop_occ.add(lx, lz, 0.4, kind=6)
                n_plamp += 1
        bix, biz = gx - tan[0] * 2.6 + right[0] * 3.4, gz - tan[1] * 2.6 + right[1] * 3.4
        if pocket_count % 2 == 1 and ground_prop_ok(bix, biz, right[0], right[1], 0.34, 3.4, False, 2.6, 1.1, False) and prop_occ.free(bix, biz, 0.42, 1.0):
            props.append((8, s0, bix, biz, right[0], right[1], 1.0, 1.0, 0, pocket_count))
            prop_occ.add(bix, biz, 0.42, kind=8)

    # Extra planters + promenade benches + pedestrian bollard/lantern lamps along wider pavements near shops
    n_extra_planter = 0
    for s0 in np.arange(240, LENGTH - 240, 53.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        side = 1 if int(s0 // 37) % 2 else -1
        lat_off = hw + 4.9 + (int(s0) % 3) * 0.7
        px, pz = pos + right * side * lat_off
        nx, nz = tan[0], tan[1]  # planter length along tangent
        if ground_prop_ok(px, pz, nx, nz, 0.95, 3.3, True, 2.4, 1.1, True) and prop_occ.free(px, pz, 1.15, 3.0):
            props.append((7, float(s0), px, pz, nx, nz, 2.3, 0.95, int(s0) % 3, int(s0) % 11))
            prop_occ.add(px, pz, 1.05, kind=7)
            n_extra_planter += 1
        # occasional plaza lamp along promenade verge
        if int(s0 // 31) % 7 == 0:
            lx, lz = pos + right * side * (hw + 6.6)
            if ground_prop_ok(lx, lz, -right[0] * side, -right[1] * side, 0.24, 4.2, True, 3.0, 1.2, True) and prop_occ.free(lx, lz, 0.4, 2.0):
                if exist_pole_tree.query([lx, lz])[0] > 8.0:
                    props.append((6, float(s0), lx, lz, -right[0] * side, -right[1] * side, 1.0, 1.0, int(s0) % 2, 0))
                    prop_occ.add(lx, lz, 0.4, kind=6)
                    n_plamp += 1


    # Avenue tree rows on wide harbourfronts / broad verges (clear of kerbs, shops and existing trees)
    n_ave_tree = 0
    new_tree_pts = [(p[2], p[3]) for p in props if p[0] == 10]
    shelter_pts = [(p[2], p[3]) for p in props if p[0] == 0]
    for s0 in np.arange(150, LENGTH - 150, 24.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        placed_side = False
        for side in ((1, -1) if int(s0 // 24) % 2 else (-1, 1)):
            if placed_side:
                break
            for lat_off in (hw + 8.4, hw + 10.0, hw + 11.8):
                p2 = pos + right * (side * lat_off)
                px, pz = float(p2[0]), float(p2[1])
                if not ground_prop_ok(px, pz, tan[0], tan[1], 0.9, 4.8, True, 4.6, 1.2, False):
                    continue
                if not far_from_shop_signs(px, pz, 6.5) or not prop_occ.free(px, pz, 1.0, 1.2):
                    continue
                if tree_tree is not None and tree_tree.query([px, pz])[0] < 10.5:
                    continue
                if any(math.hypot(px - x2, pz - z2) < 12.5 for (x2, z2) in new_tree_pts):
                    continue
                if any(math.hypot(px - x2, pz - z2) < 8.5 for (x2, z2) in shelter_pts):
                    continue
                th = 6.5 + (int(s0) % 5) * 0.25
                props.append((10, float(s0), px, pz, tan[0], tan[1], th, 0.95, int(s0) % 3, int(s0) % 17))
                prop_occ.add(px, pz, 1.0, kind=10)
                new_tree_pts.append((px, pz))
                n_tree += 1
                n_ave_tree += 1
                placed_side = True
                # companion bench facing tree on outer verge
                bx, bz = px + tan[0] * 2.7, pz + tan[1] * 2.7
                if ground_prop_ok(bx, bz, -right[0] * side, -right[1] * side, 0.8, 4.2, True, 3.2, 1.1, False) and prop_occ.free(bx, bz, 1.0, 0.4):
                    props.append((11, float(s0), bx, bz, -right[0] * side, -right[1] * side, 2.2, 0.75, 0, int(s0) % 7))
                    prop_occ.add(bx, bz, 1.0, kind=11)
                break

    # Promenade benches on wider verges (facing street / promenade), avoiding windows and poles
    n_prom_bench = 0
    for s0 in np.arange(210, LENGTH - 210, 76.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        side = 1 if int(s0 // 47) % 2 else -1
        for lat_off in (hw + 4.6, hw + 5.6, hw + 6.8):
            bx, bz = pos + right * side * lat_off
            nx, nz = right[0] * side, right[1] * side  # seat back toward building, facing road like HK promenade benches
            if ground_prop_ok(bx, bz, nx, nz, 0.85, 3.4, True, 2.2, 1.1, True) and prop_occ.free(bx, bz, 1.1, 1.5):
                if bench_tree is None or bench_tree.query([bx, bz])[0] > 5.0:
                    props.append((11, float(s0), bx, bz, nx, nz, 2.2, 0.75, int(s0) % 2, int(s0) % 5))
                    prop_occ.add(bx, bz, 1.1, kind=11)
                    n_prom_bench += 1
                    break

    # Tactile paving bars on surveyed walks (variant 3 of kind 12, drawn higher at y=4.985 in C#)
    n_tactile = 0
    for s0 in np.arange(310, LENGTH - 310, 53.0):
        pos, tan, right = route_frame(s0)
        hw = float(circ.half_width(s0)[0])
        side = 1 if int(s0 // 53) % 2 else -1
        tx, tz = pos + right * side * (hw + 3.6)
        cpts = np.array([[tx - 0.35, tz - 1.5], [tx + 0.35, tz - 1.5], [tx + 0.35, tz + 1.5], [tx - 0.35, tz + 1.5]])
        if not circ.clear_carriageway(cpts, 3.1).all():
            continue
        if not all(mask_at(walk_mask, px, pz) for px, pz in cpts):
            continue
        if min_building_dist((tx, tz)) < 1.8:
            continue
        if not prop_occ.free(tx, tz, 0.4, 0.3):
            continue
        props.append((12, float(s0), tx, tz, right[0], right[1], 0.62, 3.0, 3, 1))
        n_tactile += 1

    # Write props CSV sorted by kind then station
    props.sort(key=lambda r: (r[0], r[1]))
    prop_csv_path = os.path.join(args.out_dir, "curbside-props.csv")
    with open(prop_csv_path, "w", newline="", encoding="utf-8") as f:
        for (kind, s0, x, z, nx, nz, a, b, var, seed) in props:
            f.write(f"{kind},{s0:.2f},{x:.3f},{z:.3f},{nx:.5f},{nz:.5f},{a:.2f},{b:.2f},{var},{seed}\n")

    pcounts = collections.Counter(p[0] for p in props)
    summary = {
        "shops_total": len(final_shops),
        "shop_kinds": dict(sorted(kind_counts.items())),
        "shops_by_src": dict(collections.Counter(c["src"] for c in final_shops)),
        "props_total": len(props),
        "prop_kinds": dict(sorted(pcounts.items())),
        "pocket_clusters": pocket_count,
        "elapsed_s": round(time.time() - T0, 2),
    }
    import json
    with open(os.path.join(WORK_DIR, "generation_summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, ensure_ascii=False, indent=2)
    print("[curbside] DONE", json.dumps(summary, ensure_ascii=False), flush=True)

    # Save a diagnostic map showing selected shops with outward normals + props
    make_diag_map(circ, final_shops, props, WORK_DIR)


def make_diag_map(circ, shops, props, out_dir):
    minx, minz = circ.centres[:, 0].min() - 250, circ.centres[:, 1].min() - 250
    maxx, maxz = circ.centres[:, 0].max() + 250, circ.centres[:, 1].max() + 250
    scale = 0.32
    W, H = int((maxx - minx) * scale), int((maxz - minz) * scale)
    im = Image.new("RGB", (W, H), (24, 27, 32))
    dr = ImageDraw.Draw(im)
    fnt = ImageFont.truetype("C:/Windows/Fonts/arialbd.ttf", 13)

    def P(x, z):
        return ((x - minx) * scale, (z - minz) * scale)

    dr.line([P(x, z) for x, z in circ.centres], fill=(230, 195, 60), width=3)
    for s in range(0, int(LENGTH), 1000):
        i = int(s / (LENGTH / circ.n)) % circ.n
        x, z = circ.centres[i]
        dr.text(P(x, z), str(s), fill=(255, 255, 255), font=fnt)

    kcol = {0: (255, 110, 90), 1: (255, 195, 70), 2: (90, 190, 255), 3: (160, 160, 170), 4: (120, 120, 140)}
    for c in shops:
        x, z = P(c["x"], c["z"])
        col = kcol[c["kind"]]
        dr.ellipse([x - 2.5, z - 2.5, x + 2.5, z + 2.5], fill=col)
        ex, ez = P(c["x"] + c["nx"] * 5, c["z"] + c["nz"] * 5)
        dr.line([(x, z), (ex, ez)], fill=col, width=1)

    pcol = {0: (60, 255, 160), 1: (255, 80, 80), 2: (120, 230, 255), 3: (255, 60, 180), 4: (80, 220, 220),
            5: (40, 160, 80), 6: (255, 255, 180), 7: (80, 180, 70), 8: (210, 130, 60), 9: (255, 50, 50),
            10: (40, 220, 90), 11: (210, 160, 100), 12: (120, 105, 90)}
    for p in props:
        x, z = P(p[2], p[3])
        col = pcol.get(p[0], (255, 255, 255))
        if p[0] == 12:
            if p[8] == 3:
                continue
            sz = 1.4
            dr.rectangle([x - sz, z - sz, x + sz, z + sz], fill=(105, 98, 88))
        elif p[0] == 10:
            dr.ellipse([x - 4, z - 4, x + 4, z + 4], fill=col)
        else:
            dr.ellipse([x - 2, z - 2, x + 2, z + 2], fill=col)
    im.save(os.path.join(out_dir, "placement_map.png"))


if __name__ == "__main__":
    main()
