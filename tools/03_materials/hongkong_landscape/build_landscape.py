#!/usr/bin/env python3
"""Build Hong Kong bare-lot landscape triangle meshes, props, and placement metadata.

HK80 metres: X = E - 835000, Z = 819000 - N (north = smaller Z). Ground plane y=5.015m.

Outputs:
1) release/godot/assets/models/hongkong/routes/empty-lot-surfaces.bin
   Binary little-endian:
     4 bytes ASCII magic 'HKL1'
     int32 version (=1)
     int32 materialCount
     per material:
       int32 utf8NameByteLength, bytes name (PNG basename without extension under routes/landscape/)
       float32 uvWorldMetres (informational; tiled UVs are already divided by this value)
       float32 roughness, float32 normalScale (normalScale <= 0 -> no normal map)
       int32 textureRepeat (1=repeat, 0=clamp/court)
     int32 chunkCount
     per chunk:
       int32 materialIndex
       int32 vertexCount
       int32 indexCount (triangle index triples)
       vertexCount records of 5 float32: x, y, z, u, v
       indexCount int32 indices

2) release/godot/assets/models/hongkong/routes/empty-lot-props.csv
   No header; lines beginning with # are comments. Columns:
     kind,x,y,z,yaw,p0,p1,p2   (all floats, invariant culture)
   yaw is standard Godot Y rotation (Basis(Vector3.Up, yaw)): local +X maps to (cos yaw, 0, -sin yaw).
   Python helper yaw_for_dir(dx,dz) = atan2(-dz, dx) aligns local +X with horizontal direction (dx,dz).
   y is ground/base world elevation except kind 9 where y is the rail centre world elevation:
     1 tree:        x,z base, p0=height, p1=spread, p2=variant
     2 bench:       x,z base (CityFurnitureKit.PlaceBench), yaw model rotation
     3 lamp:        x,z base (CityFurnitureKit.PlaceLamp), yaw model rotation
     4 planter:     x,z base (CityFurnitureKit.PlacePlanter), yaw model rotation
     5 trash can:   x,z base (CityFurnitureKit.PlaceTrashCan), yaw model rotation
     6 stone kerb:  centre x,z, base y, p0=length(local X), p1=width, p2=height (0.10-0.16m)
     7 hoop:        x,z base, yaw such that local +X points toward court centre, p0 unused
     8 fence post:  x,z base, y=ground, p0=height, p1=radius
     9 fence rail:  x,z centre, y=centre world Y, yaw along rail, p0=length, p1=height, p2=depth
    10 futsal goal: x,z goal-line centre, y=base, local +X points toward pitch centre, p0=width,p1=height,p2=depth
    11 bollard:    x,z base, y=base, p0=height (emissive cap + closed metal body in C#)
    12 shrub:      x,z placement base, y=base elevation (planter shrubs pass elevated y), yaw, p0=height,p1=spread,p2 unused
"""
from __future__ import annotations

import json
import math
import os
import pickle
import struct
import time
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np
import shapely
from shapely import LineString, MultiPolygon, Point, Polygon, box
from shapely.geometry.base import BaseGeometry
from shapely.ops import nearest_points, polylabel
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[3]
ROUTES = ROOT / "release/godot/assets/models/hongkong/routes"
WORK = ROOT / "logs/hk-landscape-work"
WORK.mkdir(parents=True, exist_ok=True)
L_TRACK = 21044.531
GROUND_Y = 5.015

MATS = [
    # id, texture stem, uv tile metres, roughness, normal scale, repeat
    (0, "granite_plaza", 4.8, 0.84, 0.55, 1),
    (1, "granite_border", 4.8, 0.86, 0.50, 1),
    (2, "promenade_deck", 4.8, 0.74, 0.65, 1),
    (3, "promenade_paver", 3.2, 0.88, 0.50, 1),
    (4, "grass_lawn", 7.0, 0.96, 0.45, 1),
    (5, "planting_mulch", 2.4, 0.94, 0.70, 1),
    (6, "court_basketball", 1.0, 0.80, 0.0, 0),
    (7, "court_futsal", 1.0, 0.80, 0.0, 0),
]
M_GRANITE, M_BORDER, M_DECK, M_PAVER, M_GRASS, M_MULCH, M_BASKET, M_FUTSAL = range(8)


def log(*args):
    print(f"[{time.strftime('%H:%M:%S')}]", *args, flush=True)


def polys_of(geom: BaseGeometry | None, min_area: float = 0.0) -> list[Polygon]:
    if geom is None or geom.is_empty:
        return []
    if geom.geom_type == "Polygon":
        return [geom] if geom.area >= min_area else []
    if geom.geom_type in ("MultiPolygon", "GeometryCollection"):
        out: list[Polygon] = []
        for g in geom.geoms:
            out.extend(polys_of(g, min_area))
        return out
    return []


def fast_polys(geom: BaseGeometry | None, min_area: float = 0.004) -> list[Polygon]:
    out = []
    for p in polys_of(geom, min_area):
        if p.is_valid:
            out.append(p)
        else:
            out.extend(polys_of(shapely.make_valid(p), min_area))
    return out


def clean(geom: BaseGeometry, min_area: float = 0.05, min_hole: float = 0.4) -> list[Polygon]:
    out: list[Polygon] = []
    for p in polys_of(geom, min_area):
        try:
            shell = p.exterior
            holes = [r for r in p.interiors if Polygon(r).area >= min_hole]
            q = Polygon(shell, holes)
            if not q.is_valid:
                q = shapely.make_valid(q)
            for z in polys_of(q, min_area):
                out.append(z)
        except Exception:
            continue
    return out


def yaw_for_dir(dx: float, dz: float) -> float:
    return math.atan2(-dz, dx)


def oriented_rect(cx: float, cz: float, length: float, width: float, angle: float) -> Polygon:
    ca, sa = math.cos(angle), math.sin(angle)
    ux, uz = ca, sa
    vx, vz = -sa, ca
    hl, hw = length * 0.5, width * 0.5
    return Polygon([
        (cx - ux * hl - vx * hw, cz - uz * hl - vz * hw),
        (cx + ux * hl - vx * hw, cz + uz * hl - vz * hw),
        (cx + ux * hl + vx * hw, cz + uz * hl + vz * hw),
        (cx - ux * hl + vx * hw, cz - uz * hl + vz * hw),
    ])


def rounded_rect(cx: float, cz: float, length: float, width: float, angle: float, radius: float = 1.2) -> Polygon:
    r = min(radius, width * 0.45, length * 0.45)
    inner_l = max(0.4, length - 2 * r)
    inner_w = max(0.4, width - 2 * r)
    p = oriented_rect(cx, cz, inner_l, inner_w, angle)
    q = p.buffer(r, resolution=4)
    ca, sa = math.cos(angle), math.sin(angle)
    # buffer expanded along rotated axes symmetrically, centre unchanged
    return q


def ellipse_poly(cx: float, cz: float, rx: float, rz: float, angle: float, n: int = 28) -> Polygon:
    ca, sa = math.cos(angle), math.sin(angle)
    pts = []
    for i in range(n):
        t = 2 * math.pi * i / n
        lx, ly = rx * math.cos(t), rz * math.sin(t)
        # local x along angle, local y perpendicular (world z)
        pts.append((cx + lx * ca - ly * sa, cz + lx * sa + ly * ca))
    return Polygon(pts)


def angle_of(vec: np.ndarray) -> float:
    return math.atan2(float(vec[1]), float(vec[0]))


def build_free_cache():
    cache = WORK / "free_base_cache_v7.pkl"
    if cache.exists():
        log("Loading cached free-space geometry")
        return pickle.load(open(cache, "rb"))

    t0 = time.time()
    g = pickle.load(open(ROOT / "art_sources/hongkong_reference/district_geom.pkl", "rb"))
    path = np.loadtxt(ROUTES / "victoria-harbour.path", delimiter=",")
    # Verify against road-centres.csv (identical track centre line in current route).
    road_centres = np.loadtxt(ROUTES / "road-centres.csv", delimiter=",")
    if road_centres.shape == path.shape and np.max(np.abs(road_centres - path)) < 0.01:
        path = road_centres
    track_line = LineString(path)
    track_len = float(track_line.length)
    s_arr = np.arange(0.0, L_TRACK, 1.5)
    frac = s_arr / L_TRACK
    # Interpolate path along arc length for uniform s samples
    cum = np.r_[0.0, np.cumsum(np.linalg.norm(np.diff(path, axis=0), axis=1))]
    px = np.interp(frac * track_len, cum, path[:, 0])
    pz = np.interp(frac * track_len, cum, path[:, 1])
    pts = np.stack([px, pz], axis=1)

    rows = [l.split(",") for l in open(ROUTES / "night-road.csv", encoding="utf-8", errors="ignore") if len(l.split(",")) == 3]
    hw = np.array([float(r[1]) for r in rows])
    hi = np.interp(s_arr, np.arange(len(hw)) * L_TRACK / len(hw), hw)
    wid = [(320.0,756.5),(830.5,1297.8),(1357.8,1948.0),(2055.7,2686.1),(2728.1,2838.9),(2990.1,3110.1),
           (3556.0,4734.1),(6780.5,7281.9),(7321.7,7470.7),(7578.4,7762.5),(7892.2,8716.2),(9018.7,9329.2),
           (9375.2,9523.2),(9565.2,9869.0),(10198.9,10647.3),(11011.0,11236.8),(11286.8,11772.1),(11808.0,11931.5),
           (12087.8,12272.4),(12953.9,14180.9),(14499.8,15693.2),(17876.8,18343.0),(20846.3,21035.7)]
    for a, b in wid:
        m = (s_arr >= a) & (s_arr <= b)
        edge = np.minimum(s_arr - a, b - s_arr)
        t = np.clip(edge / 38.0, 0, 1)
        hi[m] += 0.5 * (t * t * (3 - 2 * t))[m]
    st_raw = [l.split(",") for l in open(ROUTES / "central-structures.csv", encoding="utf-8-sig") if len(l.split(",")) >= 4]
    structures = [(float(r[0]), float(r[1]), float(r[2]), float(r[3])) for r in st_raw]
    hw_final = hi.copy()
    for a, b, rise, ramp in structures:
        if rise >= 0:
            continue
        dist = np.maximum(a - s_arr, s_arr - b)
        m = dist < 85
        t = np.clip(dist[m] / 85.0, 0, 1)
        hw_final[m] = np.minimum(hw_final[m], 5.5 + (hw_final[m] - 5.5) * (t * t * (3 - 2 * t)))

    # Variable-width corridor from oriented quads (main track HalfWidth+2.5; tunnels +9; parallel slip roads +6.5)
    norm = np.stack([-np.gradient(pts[:, 1]), np.gradient(pts[:, 0])], axis=1)
    norm /= np.maximum(1e-6, np.linalg.norm(norm, axis=1))[:, None]
    half = hw_final + 2.5
    elev_half = hw_final + 11.5
    tun = np.zeros(len(s_arr), dtype=bool)
    elev = np.zeros(len(s_arr), dtype=bool)
    for a, b, rise, ramp in structures:
        if rise < 0:
            m = (s_arr >= a - 65) & (s_arr <= b + 65)
            tun |= m
            half[m] = np.maximum(half[m], hw_final[m] + 9.0)
        else:
            # Full elevated section including ramp; keep trees/courts clear of deck shadow corridor
            em = (s_arr >= a - 8) & (s_arr <= b + 8)
            elev |= em
    m_slip = (s_arr >= 14480) & (s_arr <= 15740)
    half[m_slip] = np.maximum(half[m_slip], hw_final[m_slip] + 6.5)
    quads, equads = [], []
    for i in range(len(pts) - 1):
        a, b, n = pts[i], pts[i + 1], norm[i]
        if np.linalg.norm(b - a) > 30:
            continue
        h = max(half[i], half[i + 1])
        quads.append(Polygon([a + n * h, b + n * h, b - n * h, a - n * h]))
        if elev[i]:
            eh = max(elev_half[i], elev_half[i + 1])
            equads.append(Polygon([a + n * eh, b + n * eh, b - n * eh, a - n * eh]))
    track_corr = shapely.union_all(quads, grid_size=0.05)
    elevated_corr = shapely.union_all(equads, grid_size=0.05)
    log(f"Track corridor built {time.time() - t0:.1f}s")

    search = track_line.buffer(205.0, resolution=16)
    streets = []
    for line, sh in zip(g["streets"], g["street_half"]):
        if len(line) >= 2:
            ls = LineString(line)
            if ls.intersects(search):
                streets.append(ls.buffer(max(6.6, float(sh)) + 2.0, cap_style="flat", join_style="mitre"))
    st_u = shapely.union_all(streets, grid_size=0.05)
    log(f"Streets union {time.time() - t0:.1f}s")

    water_raw = shapely.union_all([p for p in g["water"] if p.intersects(search.buffer(40))])
    water_ex = water_raw.buffer(2.0)

    vis = np.fromfile(ROUTES / "street-visible.bin", dtype=np.uint8)
    blds = [p for i, (h, p) in enumerate(g["towers"]) if i < len(vis) and vis[i] > 0 and p.intersects(search.buffer(35))]
    blds += [h[2] for h in pickle.load(open(ROOT / "art_sources/hongkong_reference/kowloon_hulls.pkl", "rb")) if h[2].intersects(search.buffer(35))]
    for v in pickle.load(open(ROOT / "art_sources/hongkong_reference/landmark_exact_footprints.pkl", "rb")).values():
        blds.append(v["ground"])
    blds = [p if p.is_valid else shapely.make_valid(p) for p in blds]
    bld_u = shapely.union_all(blds).buffer(1.2)
    log(f"Buildings union {len(blds)} {time.time() - t0:.1f}s")

    # Existing HarbourPublicSpace ground furniture and pits (base elevation 4.965-4.99): keep clear holes.
    prop_excl = []
    for name, radius in [("local-seats.csv", 2.6), ("pavement-infill.csv", 2.15), ("local-pits.csv", 1.9)]:
        arr = np.loadtxt(ROUTES / name, delimiter=",")
        for row in arr:
            prop_excl.append(Point(float(row[0]), float(row[1])).buffer(radius, resolution=12))
    # Local tree pits from local-trees.csv are already covered by local-pits; add trunk circles for local-trees.
    for row in np.loadtxt(ROUTES / "local-trees.csv", delimiter=","):
        prop_excl.append(Point(float(row[0]), float(row[1])).buffer(2.1, resolution=12))
    # Footbridge stairs touch the ground along their ramp; never pave over the stair footprint.
    stairs_u = []
    for row in np.loadtxt(ROUTES / "footbridge-stairs.csv", delimiter=","):
        stairs_u.append(LineString([(row[0], row[1]), (row[2], row[3])]).buffer(float(row[5]) * 0.5 + 1.0, cap_style="flat"))
    # Footbridge piers
    pier_file = ROUTES / "footbridge-piers.csv"
    if pier_file.exists():
        for row in np.loadtxt(pier_file, delimiter=","):
            prop_excl.append(Point(float(row[0]), float(row[1])).buffer(2.0, resolution=12))
    prop_u = shapely.union_all(prop_excl + stairs_u, grid_size=0.05)

    obstacles = shapely.union_all([track_corr, st_u, water_ex, bld_u, prop_u], grid_size=0.05)
    free = search.difference(obstacles, grid_size=0.05)
    parks = shapely.union_all([p for p in g["park"] if p.intersects(search.buffer(10))])
    # Bare grey areas exclude existing HongKongParks green polygons (inset 0.8m to avoid overlap on grass edge).
    bare = free.difference(parks.buffer(-0.8))

    # Tree-specific exclusion corridors: elevated bridge footprints plus parallel slip roads and structure piers.
    tree_excl = elevated_corr
    # Covered walkway side columns at +/-1.16m: trees stay outside 2.6m of covered walk centrelines.
    cw = [LineString([(r[0], r[1]), (r[2], r[3])]).buffer(2.6) for r in np.loadtxt(ROUTES / "covered-walks.csv", delimiter=",")]
    tree_excl = shapely.union_all([tree_excl] + cw, grid_size=0.05)

    data = dict(bare=bare, free=free, water_raw=water_raw, track_line=track_line, track_len=track_len,
                s_arr=s_arr, hw_final=hw_final, track_corr=track_corr, elevated_corr=elevated_corr,
                tree_excl=tree_excl, obstacles=obstacles)
    pickle.dump(data, open(cache, "wb"))
    log(f"Cached bare geometry area={bare.area:.0f} in {time.time() - t0:.1f}s")
    return data


def nearest_s_and_angle(x: float, z: float, track_line: LineString, track_len: float, path_pts: np.ndarray) -> tuple[float, float]:
    p = Point(x, z)
    d_along = float(track_line.project(p))
    s = d_along * L_TRACK / track_len
    # Tangent angle from closest point along polyline
    a = track_line.interpolate(max(0.0, d_along - 4.0))
    b = track_line.interpolate(min(track_line.length, d_along + 4.0))
    return s, math.atan2(b.y - a.y, b.x - a.x)


def select_lots(data, max_lots=190, max_total_area=470000.0) -> list[Polygon]:
    bare = data["bare"]
    track_line, track_len = data["track_line"], data["track_len"]
    candidates = []
    for p0 in clean(bare, min_area=150.0, min_hole=2.0):
        p0 = p0.simplify(0.32, preserve_topology=True)
        for q in clean(p0, min_area=150.0, min_hole=2.0):
            band = q.intersection(track_line.buffer(170.0, resolution=12))
            for piece in clean(band, min_area=160.0, min_hole=2.0):
                # Subdivide oversized dendritic open-space corridors into 135m urban district tiles
                # aligned to the nearest track/street direction. Outer natural coast/building/street boundaries remain intact.
                subpieces = [piece]
                if piece.area > 21000 or max(piece.bounds[2] - piece.bounds[0], piece.bounds[3] - piece.bounds[1]) > 210:
                    c0 = piece.centroid
                    _, ang = nearest_s_and_angle(c0.x, c0.y, track_line, track_len, None)
                    # Snap angle to 15-degree increments so adjacent district seams are clean and coherent.
                    ang = round(ang / (math.pi / 12)) * (math.pi / 12)
                    ux, uz = math.cos(ang), math.sin(ang)
                    minx, minz, maxx, maxz = piece.bounds
                    # local coordinates relative to centroid projected along u and perpendicular v
                    vx, vz = -uz, ux
                    corners = np.array([(minx, minz), (maxx, minz), (maxx, maxz), (minx, maxz)]) - np.array([c0.x, c0.y])
                    lu = corners @ np.array([ux, uz])
                    lv = corners @ np.array([vx, vz])
                    tile_l, tile_w = 138.0, 128.0
                    subpieces = []
                    nu = int(math.ceil((lu[1] - lu[0]) / tile_l)) + 1
                    nv = int(math.ceil((lv[1] - lv[0]) / tile_w)) + 1
                    u_start = math.floor(lu[0] / tile_l) * tile_l
                    v_start = math.floor(lv[0] / tile_w) * tile_w
                    for iu in range(nu):
                        for iv in range(nv):
                            uc = u_start + (iu + 0.5) * tile_l
                            vc = v_start + (iv + 0.5) * tile_w
                            cx = c0.x + ux * uc + vx * vc
                            cz = c0.y + uz * uc + vz * vc
                            tile = oriented_rect(cx, cz, tile_l, tile_w, ang)
                            if not tile.intersects(piece):
                                continue
                            subpieces.extend(clean(piece.intersection(tile), min_area=175.0, min_hole=2.0))
                for sp in subpieces:
                    if sp.area < 175:
                        continue
                    sp = sp.simplify(0.22, preserve_topology=True)
                    rp = sp.representative_point()
                    s, _ = nearest_s_and_angle(rp.x, rp.y, track_line, track_len, None)
                    near_a = sp.intersection(track_line.buffer(95.0)).area
                    score = near_a * 1.5 + min(sp.area, 14000.0) * 0.5
                    candidates.append((score, s, sp))

    candidates.sort(key=lambda t: -t[0])
    bins: dict[int, float] = defaultdict(float)
    counts: dict[int, int] = defaultdict(int)
    chosen: list[Polygon] = []
    total = 0.0
    for score, s, p in candidates:
        b = int(s // 420)
        # Per-station-bin area cap prevents giant pockets from crowding out corridor-wide rhythm.
        if counts[b] >= 3 and bins[b] >= 11000:
            continue
        if bins[b] >= 24000 or counts[b] >= 6:
            continue
        chosen.append(p)
        counts[b] += 1
        bins[b] += p.area
        total += p.area
        if len(chosen) >= max_lots or total >= max_total_area:
            break
    log(f"Selected {len(chosen)} lots, area={total:.0f} m2 across {len(bins)} station bins")
    return chosen


class LotComposer:
    def __init__(self, data):
        self.data = data
        self.track_line = data["track_line"]
        self.track_len = data["track_len"]
        self.hw_arr = data["hw_final"]
        self.s_arr = data["s_arr"]
        self.water = data["water_raw"]
        self.tree_excl = data["tree_excl"]
        shapely.prepare(self.tree_excl)
        path_xy = np.array(self.track_line.coords)
        cum = np.r_[0.0, np.cumsum(np.linalg.norm(np.diff(path_xy, axis=0), axis=1))]
        dense_d = np.linspace(0.0, self.track_len, int(self.track_len / 2.0) + 1)
        self.track_kd_xy = np.stack([np.interp(dense_d, cum, path_xy[:, 0]), np.interp(dense_d, cum, path_xy[:, 1])], axis=1)
        self.track_kd_s = dense_d * (L_TRACK / self.track_len)
        self.track_kd = cKDTree(self.track_kd_xy)
        self.rng = np.random.default_rng(20270101)

        self.regions: list[tuple[int, Polygon, tuple | None]] = []  # mat, poly, court uv frame (cx,cz,ux,uz,L,W)
        self.courts = []  # dict(kind, cx, cz, angle, L, W)
        self.props: list[tuple[int, float, float, float, float, float, float, float]] = []
        self.tree_xy: list[tuple[float, float]] = []
        self.bench_xy: list[tuple[float, float]] = []
        self.lamp_xy: list[tuple[float, float]] = []
        self.kerbs_pts: list[tuple[float, float]] = []
        self.used_beds: list[Polygon] = []
        self.cameras: list[tuple[str, float, float, float, float, float, float, float]] = []
        self.lot_stats = []

        # Existing trees to avoid (local-trees and pavement-infill tree flag)
        existing = []
        for row in np.loadtxt(ROUTES / "local-trees.csv", delimiter=","):
            existing.append((float(row[0]), float(row[1])))
        for row in np.loadtxt(ROUTES / "pavement-infill.csv", delimiter=","):
            if row[4] > 0.5:
                existing.append((float(row[0]), float(row[1])))
        self.existing_trees = np.array(existing) if existing else np.zeros((0, 2))

    def hw_at(self, s: float) -> float:
        return float(np.interp(s % L_TRACK, self.s_arr, self.hw_arr))

    def near_track_ok(self, x: float, z: float, margin: float) -> tuple[bool, float]:
        dist, idx = self.track_kd.query([x, z], k=1)
        s = float(self.track_kd_s[int(idx)])
        return float(dist) >= self.hw_at(s) + margin, s

    def far_from_existing_trees(self, x: float, z: float, min_d: float = 6.2) -> bool:
        if len(self.existing_trees) == 0:
            return True
        d2 = (self.existing_trees[:, 0] - x) ** 2 + (self.existing_trees[:, 1] - z) ** 2
        return float(d2.min()) >= min_d * min_d

    def far_from_list(self, pts: list[tuple[float, float]], x: float, z: float, min_d: float) -> bool:
        return all((px - x) ** 2 + (pz - z) ** 2 >= min_d * min_d for px, pz in pts)

    def add_prop(self, kind: int, x: float, y: float, z: float, yaw: float = 0.0,
                 p0: float = 0.0, p1: float = 0.0, p2: float = 0.0):
        self.props.append((kind, x, y, z, yaw, p0, p1, p2))

    def carve(self, target: BaseGeometry, mat: int, allowed: list[tuple[BaseGeometry, ...]] | None = None,
              frame=None, min_area: float = 0.08) -> float:
        """Subtract target from currently uncovered geometry and append non-overlapping material polygons.

        Simpler bookkeeping: maintain a list of (mat, geom, frame) layers? No overlapping allowed, so
        keep self._free_regions per lot during composition and merge at lot end.
        """
        raise NotImplementedError  # replaced by LotSession

    def try_court(self, P: Polygon, theme_idx: int) -> tuple[int, Polygon, tuple] | None:
        if P.area < 2100:
            return None
        s_c, ang0 = nearest_s_and_angle(P.centroid.x, P.centroid.y, self.track_line, self.track_len, None)
        # Minimum spacing between community courts along the city corridor
        for c in self.courts:
            if abs(c["s"] - s_c) < 330 or math.hypot(c["cx"] - P.centroid.x, c["cz"] - P.centroid.y) < 260:
                return None
        # Alternate basketball (majority) and futsal pitches
        n_basket = sum(1 for c in self.courts if c["kind"] == "basket")
        n_futsal = sum(1 for c in self.courts if c["kind"] == "futsal")
        if n_futsal < 4 and (theme_idx % 4 == 3 or n_basket >= 12):
            order = [(M_FUTSAL, 34.0, 22.0, "futsal"), (M_BASKET, 32.0, 19.0, "basket")]
        else:
            order = [(M_BASKET, 32.0, 19.0, "basket")]
            if n_futsal < 4 and theme_idx % 3 == 0:
                order.append((M_FUTSAL, 34.0, 22.0, "futsal"))
        avail = P.buffer(-1.3)
        if avail.is_empty:
            return None
        base_rect = shapely.minimum_rotated_rectangle(avail)
        coords = np.array(base_rect.exterior.coords[:-1])
        edges = np.diff(np.vstack([coords, coords[:1]]), axis=0)
        long_vec = edges[np.argmax(np.linalg.norm(edges, axis=1))]
        rot_ang = math.atan2(long_vec[1], long_vec[0])
        angles = []
        for base in (rot_ang, ang0, ang0 + math.pi * 0.5):
            for off in (0, 0.22, -0.22, 0.42, -0.42, 0.68, -0.68):
                a = base + off
                # normalize angle modulo pi to reduce duplicates
                a = a % math.pi
                if all(abs(a - b) > 0.12 and abs(a - b - math.pi) > 0.12 for b in angles):
                    angles.append(a)
        local_rng = np.random.default_rng(int(abs(P.centroid.x * 13 + P.centroid.y * 7)) % 100000 + 17)
        for mat, L, W, kind in order:
            spots: list[tuple[float, float]] = []
            for p in polys_of(avail, 200):
                try:
                    pp = polylabel(p, tolerance=1.2)
                    spots.append((pp.x, pp.y))
                except Exception:
                    rp = p.representative_point(); spots.append((rp.x, rp.y))
            minx, minz, maxx, maxz = avail.bounds
            for _ in range(140):
                spots.append((float(local_rng.uniform(minx, maxx)), float(local_rng.uniform(minz, maxz))))
            # Test best clearance spots first via coarse spacing
            seen = []
            for cx, cz in spots:
                if not avail.contains(Point(cx, cz)):
                    continue
                if any((cx - sx) ** 2 + (cz - sz) ** 2 < 64 for sx, sz in seen):
                    continue
                seen.append((cx, cz))
                for ang in angles:
                    r = oriented_rect(cx, cz, L, W, ang)
                    if not r.buffer(0.8).within(avail):
                        continue
                    # Avoid elevated bridge footprint and parallel slip-road corridor entirely.
                    if r.intersects(self.data["tree_excl"]):
                        continue
                    ux, uz = math.cos(ang), math.sin(ang)
                    self.courts.append(dict(kind=kind, cx=cx, cz=cz, angle=ang, L=L, W=W, s=s_c))
                    frame = (cx, cz, ux, uz, L, W)
                    self.compose_court_equipment(mat, cx, cz, ang, L, W, P)
                    return mat, r, frame
        return None

    def compose_court_equipment(self, mat: int, cx: float, cz: float, ang: float, L: float, W: float, P: Polygon):
        ux, uz = math.cos(ang), math.sin(ang)
        vx, vz = -uz, ux  # perpendicular in XZ
        def world(lx: float, lz: float) -> tuple[float, float]:
            return cx + ux * lx + vx * lz, cz + uz * lx + vz * lz

        if mat == M_BASKET:
            # Hoop stanchion origin at +/-14.15m from centre, facing inward along -sign*ux
            for sign in (-1, 1):
                hx, hz = world(sign * 14.15, 0.0)
                fx, fz = -sign * ux, -sign * uz
                self.add_prop(7, hx, GROUND_Y, hz, yaw_for_dir(fx, fz))
        else:
            # Futsal goal line at +/-15m (30m pitch inside 34x22 slab), goal depth goes outward into apron.
            for sign in (-1, 1):
                gx, gz = world(sign * 15.0, 0.0)
                fx, fz = -sign * ux, -sign * uz
                self.add_prop(10, gx, GROUND_Y, gz, yaw_for_dir(fx, fz), 5.0, 2.0, 1.5)

        # Perimeter metal fence frame on granite/paver surround, 0.35m outside court slab with a 3.6m gate gap on south long side.
        fL, fW = L + 0.7, W + 0.7
        hl, hw = fL * 0.5, fW * 0.5
        corners = [(-hl, -hw), (hl, -hw), (hl, hw), (-hl, hw)]
        gate_z = hw  # side local Z = +W/2
        for side in range(4):
            ax, az = corners[side]
            bx, bz = corners[(side + 1) % 4]
            dx, dz = bx - ax, bz - az
            seg_len = math.hypot(dx, dz)
            ux_s, uz_s = dx / seg_len, dz / seg_len
            nseg = max(1, math.ceil(seg_len / 3.0))
            stations_t = [seg_len * k / nseg for k in range(nseg + 1)]
            if abs((az + bz) * 0.5 - gate_z) < 0.05 and abs(az - bz) < 1e-4:
                # Long sideline with central gate opening: remove posts strictly inside opening and split rails
                pass
            # Build ordered fence segments excluding gate interval [seg_len/2-1.8, seg_len/2+1.8]
            intervals = [(0.0, seg_len)]
            is_gate_side = abs(az - bz) < 1e-4 and abs(az - gate_z) < 1e-4
            if is_gate_side:
                intervals = [(0.0, seg_len * 0.5 - 1.8), (seg_len * 0.5 + 1.8, seg_len)]
            for t0, t1 in intervals:
                if t1 - t0 < 0.5:
                    continue
                count = max(1, math.ceil((t1 - t0) / 3.0))
                ts = [t0 + (t1 - t0) * k / count for k in range(count + 1)]
                for t in ts:
                    lx, lz = ax + ux_s * t, az + uz_s * t
                    px, pz = world(lx, lz)
                    self.add_prop(8, px, GROUND_Y, pz, 0.0, 3.0, 0.045, 0.0)
                for ta, tb in zip(ts[:-1], ts[1:]):
                    if tb - ta < 0.05:
                        continue
                    mid_lx, mid_lz = ax + ux_s * (ta + tb) * 0.5, az + uz_s * (ta + tb) * 0.5
                    px, pz = world(mid_lx, mid_lz)
                    ddx, ddz = ux * ux_s + vx * uz_s, uz * ux_s + vz * uz_s
                    rail_yaw = yaw_for_dir(ddx, ddz)
                    length = (tb - ta) + 0.05
                    for h_off, thick in [(0.14, 0.05), (0.68, 0.028), (1.22, 0.028), (1.76, 0.028), (2.30, 0.028), (2.96, 0.055)]:
                        self.add_prop(9, px, GROUND_Y + h_off, pz, rail_yaw, length, thick, thick)
        # Two courts lamps outside fence corners facing pitch
        for lx in (-L * 0.28, L * 0.28):
            for lz in (-W * 0.5 - 2.2, W * 0.5 + 2.2):
                px, pz = world(lx, lz)
                if P.contains(Point(px, pz)):
                    self.try_lamp(px, pz, min_dist_other=14.0, min_tree_dist=4.0)

    def try_lamp(self, x: float, z: float, P: Polygon | None = None, min_dist_other: float = 28.0, min_tree_dist: float = 4.5) -> bool:
        pt = Point(x, z)
        if P is not None and not P.contains(pt):
            return False
        if not self.far_from_list(self.lamp_xy, x, z, min_dist_other):
            return False
        if not self.far_from_list(self.tree_xy, x, z, min_tree_dist):
            return False
        ok, _ = self.near_track_ok(x, z, 3.5)
        if not ok:
            return False
        yaw = float(self.rng.uniform(0, math.tau))
        self.add_prop(3, x, GROUND_Y, z, yaw)
        self.lamp_xy.append((x, z))
        return True

    def try_bench(self, x: float, z: float, dir_dx: float, dir_dz: float, P: Polygon,
                  forbidden: list[BaseGeometry] | None = None) -> bool:
        pt = Point(x, z)
        if not P.contains(pt) or not P.buffer(-0.75).contains(pt):
            return False
        if forbidden and any(f.intersects(pt.buffer(1.25)) for f in forbidden):
            return False
        if not self.far_from_list(self.bench_xy, x, z, 9.0) or not self.far_from_list(self.lamp_xy, x, z, 2.2):
            return False
        ok, _ = self.near_track_ok(x, z, 3.4)
        if not ok:
            return False
        yaw = yaw_for_dir(dir_dx, dir_dz)
        self.add_prop(2, x, GROUND_Y, z, yaw)
        self.bench_xy.append((x, z))
        # Occasional trash can beside bench (offset 2m along bench length)
        if len(self.bench_xy) % 3 == 0:
            tx, tz = x - dir_dz * 2.1, z + dir_dx * 2.1
            if P.buffer(-0.5).contains(Point(tx, tz)) and self.far_from_list(self.bench_xy, tx, tz, 1.8):
                self.add_prop(5, tx, GROUND_Y, tz, yaw)
        return True

    def try_tree(self, x: float, z: float, allowed: BaseGeometry, min_spacing: float = 6.8, height: tuple[float, float] = (7.6, 11.4)) -> bool:
        pt = Point(x, z)
        if not allowed.contains(pt):
            return False
        ok, _ = self.near_track_ok(x, z, 5.2)  # trunk net clearance to guardrail >= ~4.5m
        if not ok:
            return False
        if self.tree_excl.intersects(pt):
            return False
        if not self.far_from_existing_trees(x, z, 6.0) or not self.far_from_list(self.tree_xy, x, z, min_spacing):
            return False
        if not self.far_from_list(self.lamp_xy, x, z, 3.5):
            return False
        h = float(self.rng.uniform(*height))
        spread = float(self.rng.uniform(0.88, 1.12))
        yaw = float(self.rng.uniform(0, math.tau))
        variant = int(self.rng.integers(0, 2))
        self.add_prop(1, x, GROUND_Y, z, yaw, h, spread, variant)
        self.tree_xy.append((x, z))
        return True

    def add_kerb_ring(self, bed: Polygon, P: Polygon):
        simp = bed.exterior.simplify(0.55, preserve_topology=True)
        coords = list(simp.coords)
        for (x0, z0), (x1, z1) in zip(coords[:-1], coords[1:]):
            dx, dz = x1 - x0, z1 - z0
            length = math.hypot(dx, dz)
            if length < 0.28 or length > 8.0:
                continue
            mx, mz = (x0 + x1) * 0.5, (z0 + z1) * 0.5
            # Keep kerb strictly inside safe lot boundary (never near road corridor)
            if not P.buffer(-0.6).contains(Point(mx, mz)):
                continue
            self.add_prop(6, mx, GROUND_Y, mz, yaw_for_dir(dx, dz), length + 0.06, 0.18, 0.13)
            self.kerbs_pts.append((mx, mz))

    def populate_bed_shrubs(self, bed: Polygon):
        inner = bed.buffer(-0.45)
        if inner.is_empty:
            return
        area = inner.area
        n = max(2, min(16, int(area / 4.2)))
        rp = inner.representative_point()
        placed = []
        local = np.random.default_rng(int(abs(bed.centroid.x * 31 + bed.centroid.y * 17)) % 1000000)
        # Ring/cluster placement on mulch, deterministic and non-clumped
        for k in range(n * 8):
            if len(placed) >= n:
                break
            r = math.sqrt(float(local.uniform(0.04, 1.0))) * max(0.8, math.sqrt(area / math.pi) * 0.86)
            a = float(local.uniform(0, math.tau)) + k * 0.7
            x = rp.x + math.cos(a) * r
            z = rp.y + math.sin(a) * r
            p = Point(x, z)
            if not inner.contains(p):
                continue
            if any(math.hypot(x - px, z - pz) < 1.45 for px, pz in placed):
                continue
            placed.append((x, z))
            yaw = float(local.uniform(0, math.tau))
            self.add_prop(12, x, GROUND_Y, z, yaw, float(local.uniform(0.72, 1.18)), float(local.uniform(0.88, 1.18)), 0.0)


class LotSession:
    def __init__(self, comp: LotComposer, P: Polygon, theme: str):
        self.c = comp
        self.P = P
        self.theme = theme
        self.regions: dict[tuple[int, object], list[Polygon]] = defaultdict(list)

    def carve(self, target: BaseGeometry, mat: int, frame=None, min_area: float = 0.12):
        # Maintain exact partition in a temporary flat region list per session.
        if not hasattr(self, "_flat"):
            self._flat = [(g, -1, None) for g in polys_of(self.P, 0.01)]
        new_flat = []
        added = []
        for g, m, f in self._flat:
            if not g.intersects(target):
                new_flat.append((g, m, f))
                continue
            for q in fast_polys(g.difference(target), 0.0008):
                new_flat.append((q, m, f))
            for q in fast_polys(g.intersection(target), 0.0008):
                added.append((q, mat, frame))
        self._flat = new_flat + added

    def finish(self):
        for p, m, f in getattr(self, "_flat", []):
            # Never simplify individual material polygons separately: preserves exact shared partition edges.
            for q in fast_polys(p, 0.004):
                self.c.regions.append((m, q, f))
        return sum(p.area for p, m, f in getattr(self, "_flat", []))

    def geom_of_mat(self, mat: int) -> BaseGeometry:
        geoms = [p for m, p, _ in self.c.regions if m == mat and self.P.contains(p.representative_point())]
        return shapely.union_all(geoms) if geoms else Polygon()

    def local_geoms(self, mat: int) -> list[Polygon]:
        # Only regions created/carved in this session (track via start index recorded by composer)
        return [p for i, (m, p, _) in enumerate(self.c.regions) if i >= self.start_idx and m == mat]


def compose_lot(comp: LotComposer, P: Polygon, theme: str, theme_idx: int) -> dict:
    # First record existing region count; compose into local partition then append to comp.regions once.
    session = LotSession(comp, P, theme)
    c = comp
    court_res = c.try_court(P, theme_idx) if theme != "linear" else None
    court_geom = None
    court_frame = None
    if court_res is not None:
        cm, court_geom, court_frame = court_res
        # Try court result uses c.try_court side effects (props added only on success), carve into session
        session.carve(court_geom, cm, court_frame)

    avail = P if court_geom is None else P.difference(court_geom)
    border_w = 2.6 if theme == "waterfront" else 2.2
    inner = avail.buffer(-border_w)
    if inner.area < 60 or inner.area < avail.area * 0.28:
        # Narrow verge: single coherent permeable paver or lawn strip with tree line
        mat = M_PAVER if theme in ("waterfront", "linear") else M_GRASS
        session.carve(avail, mat)
    else:
        ring_mat = M_PAVER if theme == "waterfront" else M_BORDER
        session.carve(avail, ring_mat)
        session.carve(inner, M_PAVER if theme == "waterfront" else (M_GRASS if theme == "park" else M_GRANITE))

        cx0, cz0 = inner.representative_point().x, inner.representative_point().y
        s_near, ang_track = nearest_s_and_angle(cx0, cz0, c.track_line, c.track_len, None)
        base_ang = ang_track

        if theme == "park":
            # Cross footpaths aligned with street/track geometry, warm granite cutting through lawn
            p1 = LineString([(cx0 - math.cos(base_ang) * 180, cz0 - math.sin(base_ang) * 180),
                             (cx0 + math.cos(base_ang) * 180, cz0 + math.sin(base_ang) * 180)]).buffer(1.6, cap_style="flat")
            a2 = base_ang + math.pi * 0.5
            p2 = LineString([(cx0 - math.cos(a2) * 180, cz0 - math.sin(a2) * 180),
                             (cx0 + math.cos(a2) * 180, cz0 + math.sin(a2) * 180)]).buffer(1.35, cap_style="flat")
            paths = p1.intersection(inner).union(p2.intersection(inner))
            if paths.area > 12:
                session.carve(paths, M_GRANITE)
            path_geom = paths

            # Mulch beds in lawn away from paths and court
            beds = []
            inner_safe = inner.buffer(-2.8)
            for _ in range(80):
                if len(beds) >= 4:
                    break
                if inner_safe.is_empty:
                    break
                minx, minz, maxx, maxz = inner_safe.bounds
                bx, bz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                if not inner_safe.contains(Point(bx, bz)):
                    continue
                bed = ellipse_poly(bx, bz, float(c.rng.uniform(2.4, 4.4)), float(c.rng.uniform(2.0, 3.4)), base_ang + float(c.rng.uniform(-.4, .4)))
                if not bed.buffer(0.8).within(inner_safe) or bed.intersects(path_geom.buffer(1.8)) or bed.intersects(court_geom.buffer(3.0) if court_geom else Polygon()):
                    continue
                if any(bed.intersects(b.buffer(3.0)) for b in beds):
                    continue
                beds.append(bed)
            for b in beds:
                session.carve(b, M_MULCH)
                c.add_kerb_ring(b, P)
                c.populate_bed_shrubs(b)

            # Tree clusters on remaining grass regions
            grass_now = session._geom_of(M_GRASS, session) if hasattr(session, "_geom_of") else None
            grass_flat = [p for p, m, f in session._flat if m == M_GRASS]
            for gpoly in grass_flat:
                core = gpoly.buffer(-2.0).intersection(P.buffer(-4.0))
                if core.is_empty:
                    continue
                # Clusters around 2-3 seed points per sizeable lawn component
                n_seeds = max(1, min(4, int(core.area / 380)))
                for _ in range(n_seeds * 10):
                    if len([1 for px, pz in c.tree_xy if core.contains(Point(px, pz))]) >= n_seeds * 2 + 1:
                        break
                    minx, minz, maxx, maxz = core.bounds
                    tx, tz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                    if core.contains(Point(tx, tz)):
                        c.try_tree(tx, tz, core, min_spacing=10.8)
            # Benches and lamps along footpaths
            for path_line in (p1, p2):
                coords = list(path_line.exterior.coords)
                # sample line centreline points using LineString segment before buffer via inner intersection
            for base_line, w_half in [(
                LineString([(cx0 - math.cos(base_ang) * 160, cz0 - math.sin(base_ang) * 160), (cx0 + math.cos(base_ang) * 160, cz0 + math.sin(base_ang) * 160)]), 1.6),
                (LineString([(cx0 - math.cos(a2) * 160, cz0 - math.sin(a2) * 160), (cx0 + math.cos(a2) * 160, cz0 + math.sin(a2) * 160)]), 1.35)]:
                ln = base_line.intersection(P)
                lines = [ln] if ln.geom_type == "LineString" else list(getattr(ln, "geoms", []))
                for lseg in lines:
                    if lseg.geom_type != "LineString" or lseg.length < 12:
                        continue
                    length = lseg.length
                    for t in np.arange(10.0, max(11.0, length - 8.0), 38.0):
                        p = lseg.interpolate(float(t))
                        p2t = lseg.interpolate(min(length, float(t) + 1.0))
                        dx, dz = p2t.x - p.x, p2t.y - p.y
                        nrm = math.hypot(dx, dz) or 1.0
                        dx, dz = dx / nrm, dz / nrm
                        nx, nz = -dz, dx
                        bx, bz = p.x + nx * (w_half + 1.05), p.y + nz * (w_half + 1.05)
                        if session._in_mat(bx, bz, (M_GRASS, M_GRANITE, M_BORDER)):
                            c.try_bench(bx, bz, dx, dz, P, [g for m, g, _ in session._flat if m == M_MULCH])
                        if int(t) % 52 < 26:
                            c.try_lamp(p.x - nx * (w_half + 1.35), p.y - nz * (w_half + 1.35), P)

        elif theme == "waterfront":
            # Boardwalk field inside permeable paver promenade frame, punctuated by lawn islands and tree rows
            inner_safe = inner.buffer(-1.5)
            islands = []
            if not inner_safe.is_empty:
                for _ in range(90):
                    if len(islands) >= 3:
                        break
                    minx, minz, maxx, maxz = inner_safe.bounds
                    bx, bz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                    isl = rounded_rect(bx, bz, float(c.rng.uniform(9, 20)), float(c.rng.uniform(4.5, 8.5)), base_ang, 1.5)
                    if not isl.buffer(0.8).within(inner_safe):
                        continue
                    if court_geom is not None and isl.intersects(court_geom.buffer(3.0)):
                        continue
                    if any(isl.intersects(o.buffer(4.0)) for o in islands):
                        continue
                    islands.append(isl)
            for isl in islands:
                session.carve(isl, M_GRASS)
                # Mulch planting strip inside larger islands
                bed = ellipse_poly(isl.centroid.x, isl.centroid.y, min(3.2, isl.area ** 0.5 * 0.2), 1.6, base_ang)
                if bed.buffer(0.4).within(isl) and bed.area > 5:
                    session.carve(bed, M_MULCH)
                    c.add_kerb_ring(bed, P)
                    c.populate_bed_shrubs(bed)

            grass_flat = [p for p, m, f in session._flat if m == M_GRASS]
            for gpoly in grass_flat:
                core = gpoly.buffer(-1.6).intersection(P.buffer(-3.6))
                if core.is_empty:
                    continue
                minx, minz, maxx, maxz = core.bounds
                for _ in range(min(48, max(14, int(core.area / 125)))):
                    tx, tz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                    c.try_tree(tx, tz, core, min_spacing=11.5)

            # Linear promenade benches facing water + lamps + timber-toned bollards along outer frame
            water_boundary = c.water.boundary
            mulch_geoms = [p for p, m, f in session._flat if m == M_MULCH]
            for k in range(9):
                minx, minz, maxx, maxz = inner.bounds
                px, pz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                pt = Point(px, pz)
                if not inner.contains(pt) or not session._in_mat(px, pz, (M_DECK, M_PAVER)):
                    continue
                near_w = nearest_points(pt, water_boundary)[1]
                wx, wz = near_w.x - px, near_w.y - pz
                wn = math.hypot(wx, wz) or 1.0
                wx, wz = wx / wn, wz / wn
                # Bench sits on outer paver/deck ring, faces water (local X along bench length -> perpendicular to water vector)
                bx, bz = px + wx * 0.6, pz + wz * 0.6
                if session._in_mat(bx, bz, (M_PAVER, M_DECK, M_BORDER)):
                    # Bench length along local X: choose direction along promenade tangent
                    tx, tz = -wz, wx
                    c.try_bench(bx, bz, tx, tz, P, mulch_geoms)
                if k % 3 == 0:
                    lx, lz = px - wx * 1.2, pz - wz * 1.2
                    c.try_lamp(lx, lz, P)
                if k % 2 == 1:
                    ox, oz = px + wx * 1.1, pz + wz * 1.1
                    if P.buffer(-0.8).contains(Point(ox, oz)) and c.far_from_list(c.tree_xy, ox, oz, 3.0):
                        c.add_prop(11, ox, GROUND_Y, oz, 0.0, 0.78, 0.0, 0.0)

        else:  # plaza (and plaza lots with court)
            inner_safe = inner.buffer(-1.2)
            islands = []
            # Lawn panels in granite forecourts (estate/podium plaza rhythm)
            for _ in range(110):
                if len(islands) >= (2 if court_geom is not None else 4):
                    break
                if inner_safe.is_empty:
                    break
                minx, minz, maxx, maxz = inner_safe.bounds
                bx, bz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                isl = rounded_rect(bx, bz, float(c.rng.uniform(8, 17)), float(c.rng.uniform(4.8, 9.0)), base_ang + float(c.rng.uniform(-.18, .18)), 1.5)
                if not isl.buffer(0.8).within(inner_safe):
                    continue
                if court_geom is not None and isl.intersects(court_geom.buffer(4.5)):
                    continue
                if any(isl.intersects(o.buffer(4.2)) for o in islands):
                    continue
                islands.append(isl)
            for isl in islands:
                session.carve(isl, M_GRASS)
                if isl.area > 36:
                    bed = ellipse_poly(isl.centroid.x, isl.centroid.y, 2.5, 1.9, base_ang)
                    if bed.buffer(0.5).within(isl):
                        session.carve(bed, M_MULCH)
                        c.add_kerb_ring(bed, P)
                        c.populate_bed_shrubs(bed)

            grass_flat = [p for p, m, f in session._flat if m == M_GRASS]
            for gpoly in grass_flat:
                core = gpoly.buffer(-1.4).intersection(P.buffer(-3.8))
                if core.is_empty:
                    continue
                minx, minz, maxx, maxz = core.bounds
                for _ in range(24):
                    tx, tz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                    if core.contains(Point(tx, tz)):
                        c.try_tree(tx, tz, core, min_spacing=10.6)

            # Plaza perimeter tree-pit squares with stone kerbs on granite (strictly clear of islands/court)
            occupied_geom = shapely.union_all([p for p, m, f in session._flat if m in (M_GRASS, M_MULCH)])
            if court_geom is not None:
                occupied_geom = shapely.union_all([occupied_geom, court_geom])
            pit_band = inner.difference(inner.buffer(-5.0)).difference(occupied_geom.buffer(2.2))
            pits = []
            if not pit_band.is_empty:
                minx, minz, maxx, maxz = pit_band.bounds
                for _ in range(120):
                    if len(pits) >= 5:
                        break
                    px, pz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                    pit = oriented_rect(px, pz, 2.4, 2.4, base_ang)
                    if not pit.buffer(0.4).within(pit_band):
                        continue
                    if any(pit.intersects(o.buffer(6.0)) for o in pits):
                        continue
                    pits.append(pit)
            for pit in pits:
                session.carve(pit, M_MULCH)
                c.add_kerb_ring(pit, P)
                # Single ornamental tree in centre of 2.4m pit (no shrubs to choke trunk)
                rp = pit.representative_point()
                c.try_tree(rp.x, rp.y, P, min_spacing=6.8, height=(7.0, 9.4))

            # Benches beside lawn edges on granite and planters in pairs near benches
            forbidden_b = [g for p, m, f in session._flat if m == M_MULCH for g in [p]]
            for isl in islands:
                coords = list(isl.exterior.coords)
                for idx in (len(coords) // 2 + 1,):
                    if idx >= len(coords) - 1:
                        continue
                    x0, z0 = coords[idx - 1]; x1, z1 = coords[idx]
                    dx, dz = x1 - x0, z1 - z0
                    ln = math.hypot(dx, dz) or 1.0
                    dx, dz = dx / ln, dz / ln
                    mx, mz = (x0 + x1) * 0.5, (z0 + z1) * 0.5
                    # offset outward from island approx via centroid vector
                    ox, oz = mx - isl.centroid.x, mz - isl.centroid.y
                    on = math.hypot(ox, oz) or 1.0
                    bx, bz = mx + ox / on * 1.5, mz + oz / on * 1.5
                    if session._in_mat(bx, bz, (M_GRANITE, M_BORDER)):
                        c.try_bench(bx, bz, dx, dz, P, forbidden_b)
                        # Planter pair a little further along bench line
                        prx, prz = bx + dx * 3.6, bz + dz * 3.6
                        if session._in_mat(prx, prz, (M_GRANITE, M_BORDER)) and P.buffer(-1.0).contains(Point(prx, prz)):
                            if (c.far_from_list(c.tree_xy, prx, prz, 3.0)
                                and all(not fb.intersects(Point(prx, prz).buffer(1.3)) for fb in forbidden_b)
                                and (court_geom is None or not court_geom.intersects(Point(prx, prz).buffer(1.3)))):
                                if not any(isl2.intersects(Point(prx, prz).buffer(1.4)) for isl2 in islands):
                                    c.add_prop(4, prx, GROUND_Y, prz, yaw_for_dir(dx, dz))
                                    c.add_prop(12, prx, GROUND_Y + 0.52, prz, yaw_for_dir(dx, dz), 0.68, 0.85, 0.0)
            # Plaza edge lamps + bollards near corners
            for k in range(4):
                minx, minz, maxx, maxz = inner.bounds
                px, pz = float(c.rng.uniform(minx, maxx)), float(c.rng.uniform(minz, maxz))
                if session._in_mat(px, pz, (M_GRANITE, M_BORDER)):
                    c.try_lamp(px, pz, P)

    # Build cameras targeting representative nice spots for this lot (court camera or park/plaza close-up)
    cam_label = ""
    if court_geom is not None and court_res is not None:
        cm, _, _ = court_res
        label = f"{'Basket' if cm == M_BASKET else 'Futsal'}_s{int(s_near_for(comp, P)):05d}"
        ang = math.atan2(court_frame[3], court_frame[2])
        ux, uz = math.cos(ang), math.sin(ang)
        vx, vz = -uz, ux
        # Oblique corner view from 29m along length, 23m across, eye 15m above ground
        ex, ez = court_frame[0] - ux * 28 + vx * 22, court_frame[1] - uz * 28 + vz * 22
        comp.cameras.append((label, ex, GROUND_Y + 15.5, ez, court_frame[0], GROUND_Y + 1.2, court_frame[1], 50.0))
        cam_label = label
    else:
        # Use pole of inaccessibility / inner representative point for a low oblique landscape close-up
        rp = inner.representative_point() if 'inner' in locals() and not inner.is_empty else P.representative_point()
        s_l, ang_l = nearest_s_and_angle(rp.x, rp.y, c.track_line, c.track_len, None)
        ux, uz = math.cos(ang_l), math.sin(ang_l)
        ex, ez = rp.x - ux * 22 - uz * 14, rp.y - uz * 22 + ux * 14
        label = f"{theme}_s{int(s_l):05d}_{int(abs(rp.x))%1000:03d}"
        if P.area >= 450:
            comp.cameras.append((label, ex, GROUND_Y + 9.5, ez, rp.x, GROUND_Y + 1.0, rp.y, 54.0))

    session.finish()
    return {"theme": theme, "area": round(P.area, 1), "cx": round(P.centroid.x, 2), "cz": round(P.centroid.y, 2), "camera": cam_label}


def _session_in_mat(self, x: float, z: float, mats: tuple[int, ...]) -> bool:
    pt = Point(x, z)
    for p, m, f in self._flat:
        if m in mats and p.contains(pt):
            return True
    return False


def _session_geom_of(self, mat: int, session) -> BaseGeometry:
    return shapely.union_all([p for p, m, f in session._flat if m == mat])


LotSession._in_mat = _session_in_mat
LotSession._geom_of = _session_geom_of


def s_near_for(comp: LotComposer, P: Polygon) -> float:
    return nearest_s_and_angle(P.centroid.x, P.centroid.y, comp.track_line, comp.track_len, None)[0]


def choose_themes_and_compose(comp: LotComposer, lots: list[Polygon]):
    # First find sport courts in large lots in station-spread order, then compose all lots with assigned themes.
    # try_court appends court to comp.courts and equipment props immediately; run it once per chosen sport lot and pass precomputed result.
    # To keep composition pure, pre-pick sport candidates by calling try_court during main loop sorted by deterministic score.
    entries = []
    for i, P in enumerate(lots):
        cpt = P.centroid
        s, ang = nearest_s_and_angle(cpt.x, cpt.y, comp.track_line, comp.track_len, None)
        dwater = float(cpt.distance(comp.water))
        bw = comp.water.boundary
        dbank = float(P.distance(bw))
        if dwater < 34 or dbank < 20:
            theme = "waterfront" if i % 5 != 4 else "park"
        else:
            r = ((int(abs(cpt.x * 17 + cpt.y * 11)) % 100) / 100.0)
            theme = "park" if r < 0.44 else "plaza"
        entries.append((s, i, P, theme))

    # Sort sport-eligible lots by area descending so courts find roomy pockets; process non-sport in station order.
    sport_pool = [e for e in entries if e[2].area >= 2400]
    sport_pool.sort(key=lambda e: -e[2].area)
    pre_courts: dict[int, tuple[int, Polygon, tuple]] = {}
    # Space courts over s: greedy across station bins (each 500m bin at most 1-2)
    sport_bins = Counter()
    for s, i, P, theme in sport_pool:
        if pre_courts and len(pre_courts) >= 15:
            break
        b = int(s // 520)
        if sport_bins[b] >= 1:
            continue
        # Try only if min s distance to already chosen courts >= 360m
        if any(abs(c["s"] - s) < 360 for c in comp.courts):
            continue
        res = comp.try_court(P, i)
        if res is not None:
            pre_courts[i] = res
            sport_bins[b] += 1

    # Compose lots sorted by station s for coherent prop spacing and cameras. Pass precomputed court via cache.
    orig_try_court = comp.try_court
    def wrapped_try_court(P, theme_idx):
        key = id(P)
        return pre_courts_by_id.get(key, None)
    pre_courts_by_id = {id(entries_i[2]): res for i, res in pre_courts.items() for entries_i in [next(e for e in entries if e[1] == i)]}
    comp.try_court = wrapped_try_court  # type: ignore[method-assign]

    entries.sort(key=lambda e: e[0])
    stats = []
    for order_idx, (s, i, P, theme) in enumerate(entries):
        # If a court is placed in this lot, theme composition adapts nicely around it.
        stats.append(compose_lot(comp, P, theme, i))
    return stats


def emit_surfaces(comp: LotComposer, out_bin: Path):
    # Group triangles into spatial 128m chunks x material. Vertex dedup per chunk.
    chunks: dict[tuple[int, int, int], dict] = {}
    tri_count_total = 0
    mat_area = Counter()
    skipped_tris = 0
    for m, poly, frame in comp.regions:
        if m < 0 or poly.area < 0.004:
            continue
        mat_area[m] += poly.area
        tris = shapely.constrained_delaunay_triangles(poly)
        for tri in polys_of_multi_tri(tris):
            if tri.area < 0.0004:
                skipped_tris += 1
                continue
            rp = tri.representative_point()
            if not poly.covers(rp):
                skipped_tris += 1
                continue
            cx, cz = int(math.floor(rp.x / 160.0)), int(math.floor(rp.y / 160.0))
            key = (cx, cz, m)
            ch = chunks.get(key)
            if ch is None:
                ch = {"verts": [], "idx": [], "map": {}}
                chunks[key] = ch
            coords = list(tri.exterior.coords[:-1])  # 3 vertices
            # Ensure counter-clockwise in (x,z) or rely on CullMode Disabled + explicit Up normal
            base_idx = []
            for x, z in coords:
                if frame is not None:
                    fcx, fcz, ux, uz, L, W = frame
                    dx, dz = x - fcx, z - fcz
                    u = (dx * ux + dz * uz) / L + 0.5
                    v = (dx * (-uz) + dz * ux) / W + 0.5  # local perpendicular (vx=-uz,vz=ux)
                else:
                    tile = MATS[m][2]
                    u, v = x / tile, z / tile
                vk = (round(x, 3), round(z, 3), round(u, 5), round(v, 5))
                vi = ch["map"].get(vk)
                if vi is None:
                    vi = len(ch["verts"])
                    ch["map"][vk] = vi
                    ch["verts"].append((x, GROUND_Y, z, u, v))
                base_idx.append(vi)
            if base_idx[0] == base_idx[1] or base_idx[1] == base_idx[2] or base_idx[0] == base_idx[2]:
                continue
            ch["idx"].extend(base_idx)
            tri_count_total += 1

    with open(out_bin, "wb") as f:
        f.write(b"HKL1")
        f.write(struct.pack("<ii", 1, len(MATS)))
        for _, stem, tile, rough, ns, rep in MATS:
            nb = stem.encode("utf-8")
            f.write(struct.pack("<i", len(nb)))
            f.write(nb)
            f.write(struct.pack("<fffi", tile, rough, ns, rep))
        f.write(struct.pack("<i", len(chunks)))
        total_v = 0
        for (cx, cz, m), ch in sorted(chunks.items()):
            verts, idx = ch["verts"], ch["idx"]
            total_v += len(verts)
            f.write(struct.pack("<iii", m, len(verts), len(idx)))
            f.write(struct.pack(f"<{len(verts) * 5}f", *[v for rec in verts for v in rec]))
            f.write(struct.pack(f"<{len(idx)}i", *idx))
    log(f"Wrote surfaces: {len(chunks)} chunks, {len(comp.regions)} regions, {tri_count_total} tris, {total_v} verts, {out_bin.stat().st_size/1e6:.2f} MB")
    return dict(chunks=len(chunks), regions=len(comp.regions), triangles=tri_count_total, vertices=total_v,
                material_area_m2={MATS[m][1]: round(a, 1) for m, a in sorted(mat_area.items())}, skipped_tris=skipped_tris)


def polys_of_multi_tri(geom: BaseGeometry):
    if geom.geom_type == "Polygon":
        return [geom]
    return [g for g in geom.geoms if g.geom_type == "Polygon"]


def write_props(comp: LotComposer, out_csv: Path):
    with open(out_csv, "w", encoding="utf-8", newline="\n") as f:
        f.write("# HongKongEmptyLotKit props: kind,x,y,z,yaw,p0,p1,p2 (Godot Y yaw; local +X=(cos yaw,0,-sin yaw))\n")
        f.write("# kind meanings and p0..p2 documented in tools/03_materials/hongkong_landscape/build_landscape.py\n")
        for row in comp.props:
            f.write(",".join(f"{v:.4f}" if isinstance(v, float) else str(v) for v in row) + "\n")
    counts = Counter(int(r[0]) for r in comp.props)
    return dict(counts)


def main():
    t0 = time.time()
    data = build_free_cache()
    lots = select_lots(data)
    comp = LotComposer(data)
    stats = choose_themes_and_compose(comp, lots)
    area_covered = sum(p.area for _, p, _ in comp.regions)
    log(f"Composed {len(lots)} lots -> {len(comp.regions)} material regions, area={area_covered:.0f} m2 in {time.time()-t0:.1f}s")

    bin_path = ROUTES / "empty-lot-surfaces.bin"
    csv_path = ROUTES / "empty-lot-props.csv"
    surf_summary = emit_surfaces(comp, bin_path)
    prop_counts = write_props(comp, csv_path)

    # Stations: score 150m bins by beautified area close to track, pick >=30 well-spaced stations across s.
    bin_scores = np.zeros(145)
    for m, p, _ in comp.regions:
        rp = p.representative_point()
        s = nearest_s_and_angle(rp.x, rp.y, comp.track_line, comp.track_len, None)[0]
        k = min(144, int(s // 145.0))
        bin_scores[k] += p.area * (1.6 if m in (M_GRASS, M_MULCH) else 1.0) * (1.8 if m in (M_BASKET, M_FUTSAL) else 1.0)
    # Also account for courts specifically near station s
    for c in comp.courts:
        k = min(144, int(c["s"] // 145.0))
        bin_scores[k] += 5000
    order = np.argsort(-bin_scores)
    chosen_st: list[float] = []
    for k in order:
        if bin_scores[k] < 150:
            continue
        s = (float(k) + 0.5) * 145.0
        if all(abs(s - prev) >= 210 for prev in chosen_st):
            chosen_st.append(round(s, 1))
        if len(chosen_st) >= 36:
            break
    chosen_st.sort()

    # Select best 22 custom cameras: all court cameras first (up to 15), then strongest varied lot close-ups.
    court_cams = [c for c in comp.cameras if c[0].startswith(("Basket", "Futsal"))]
    other_cams = [c for c in comp.cameras if not c[0].startswith(("Basket", "Futsal"))]
    selected_cams = court_cams[:15] + other_cams[:9]
    cam_csv = WORK / "cameras_landscape.csv"
    with open(cam_csv, "w", encoding="utf-8") as f:
        for label, ex, ey, ez, tx, ty, tz, fov in selected_cams:
            f.write(f"{label},{ex:.3f},{ey:.3f},{ez:.3f},{tx:.3f},{ty:.3f},{tz:.3f},{fov:.1f}\n")

    # Save plan debug map (clipped drawing with bounding-box clipping for speed)
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, ax = plt.subplots(figsize=(18, 18))
    path_pts = np.array(comp.track_line.coords)
    cols = {0: "#c9c3b6", 1: "#99948a", 2: "#b79263", 3: "#d2d0c8", 4: "#6fa266", 5: "#6e4d36", 6: "#b85a44", 7: "#2f7483"}
    for m, p, _ in comp.regions:
        if p.geom_type == "Polygon":
            x, y = p.exterior.xy
            ax.fill(x, y, color=cols.get(m, "#999"), alpha=.85, lw=0)
    ax.plot(path_pts[:, 0], path_pts[:, 1], color="#d22", lw=.8)
    for c in comp.courts:
        ax.text(c["cx"], c["cz"], c["kind"][:2], fontsize=7, color="blue", weight="bold")
    ax.set_aspect("equal")
    ax.invert_yaxis()
    ax.autoscale_view()
    fig.savefig(WORK / "landscape_plan_map.png", dpi=150)
    plt.close(fig)

    summary = dict(
        lots=len(lots), lot_area_m2=round(sum(l.area for l in lots), 1),
        surface_region_area_m2=round(area_covered, 1), region_count=len(comp.regions),
        surface=surf_summary, props=prop_counts,
        court_count=len(comp.courts),
        courts=[dict(kind=c["kind"], s=round(c["s"], 1), x=round(c["cx"], 1), z=round(c["cz"], 1)) for c in comp.courts],
        stations=chosen_st, camera_file=str(cam_csv), camera_count=len(selected_cams),
        prop_rows=prop_counts,
    )
    # Merge meaningful named prop summary
    names = {1: "trees", 2: "benches", 3: "lamps", 4: "planters", 5: "trash_cans", 6: "kerbs", 7: "hoops",
             8: "fence_posts", 9: "fence_rails", 10: "futsal_goals", 11: "bollards", 12: "shrubs"}
    summary["props_named"] = {names[k]: v for k, v in sorted(prop_counts.items())}
    summary["station_list_csv"] = ",".join(str(s) for s in chosen_st)
    json.dump(summary, open(WORK / "summary.json", "w", encoding="utf-8"), indent=2, ensure_ascii=False)
    log("Summary:", json.dumps({k: summary[k] for k in ("lots", "surface_region_area_m2", "court_count", "props_named", "camera_count")}, ensure_ascii=False))


if __name__ == "__main__":
    main()
