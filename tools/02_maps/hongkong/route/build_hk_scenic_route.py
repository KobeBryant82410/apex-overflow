"""Build HK scenic route splice, coherent station remap, and fragment/district cleanup.

Non-destructive: reads an existing routes directory and writes all route outputs into
--out-dir (hardlinking/symlinking unchanged inputs), so callers can verify in a staging
runner before syncing to release/godot/assets/models/hongkong/routes.

Tunnels and elevated structures outside the two replaced surface windows keep their
exact world XY positions, rise, and ramp parameters; only station s offsets are remapped.
"""
from pathlib import Path
import argparse
import json
import math
import os
import pickle
import shutil
import struct

import numpy as np
import shapely as sh
from shapely.geometry import Point, Polygon, LineString, MultiPoint
from shapely import STRtree
from scipy.spatial import cKDTree, ConvexHull
from scipy.ndimage import gaussian_filter1d

OLD_L = 20790.214
GROUND = 4.78
HKCEC_CURVE = [
    (1008.0, 3220.0), (994.0, 3120.0), (988.0, 3035.0), (1002.0, 3025.0),
    (1080.0, 3042.0), (1200.0, 3080.0), (1400.0, 3070.0), (1650.0, 2990.0),
]
WHEEL_CTRL = [
    (-490.0, 2675.0), (-405.0, 2695.0), (-325.0, 2705.0), (-285.0, 2730.0),
    (-280.0, 2770.0), (-320.0, 2795.0), (-430.0, 2785.0), (-565.0, 2775.0),
]
# Windows in old runtime station s. Strictly outside all central-structures spans.
HK_WIN = (3795.0, 5120.0)
WH_WIN = (20650.0, 265.0)  # wraps through s=0

EXPLICIT_BAD_KOWLOON = {5931, 2775, 5799, 5961, 2776, 5995, 5771, 5876, 5932, 2764, 5101}


def hermite_curve(a, b, ctrl, n_step=2.0):
    from scipy.interpolate import CubicHermiteSpline
    # start/end tangents from first/last chords for now (blended later in assembly)
    pts = np.array([a] + [tuple(p) for p in ctrl] + [b], dtype=float)
    seg = np.maximum(np.linalg.norm(np.diff(pts, axis=0), axis=1), 1.0)
    s = np.concatenate([[0], np.cumsum(seg)])
    dp = np.zeros_like(pts)
    for i in range(1, len(pts) - 1):
        dp[i] = (pts[i + 1] - pts[i - 1]) / max(1e-3, s[i + 1] - s[i - 1])
    dp[0] = (pts[1] - pts[0]) / max(1e-3, seg[0])
    dp[-1] = (pts[-1] - pts[-2]) / max(1e-3, seg[-1])
    cs = CubicHermiteSpline(s, pts, dp)
    u = np.linspace(0, s[-1], max(300, int(s[-1] * 4)))
    q = cs(u)
    cum = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(q, axis=0), axis=1))])
    n = max(20, int(round(cum[-1] / n_step)))
    ss = np.linspace(0, cum[-1], n + 1)
    return np.column_stack([np.interp(ss, cum, q[:, 0]), np.interp(ss, cum, q[:, 1])])


def load_khk2(path):
    with path.open("rb") as f:
        assert f.read(4) == b"KHK2"
        cells, models = struct.unpack("<ii", f.read(8))
        out = []
        for c in range(cells):
            (nparts,) = struct.unpack("<i", f.read(4))
            hdr = [struct.unpack("<iiff", f.read(16)) for _ in range(nparts)]
            nv, ni = struct.unpack("<ii", f.read(8))
            v = np.frombuffer(f.read(nv * 12), dtype="<f4").reshape(-1, 3)
            tri = np.frombuffer(f.read(ni * 4), dtype="<i4").reshape(-1, 3)
            bounds = np.cumsum([0] + [h[0] for h in hdr])
            pof = np.searchsorted(bounds[1:-1], tri[:, 0], side="right")
            starts = np.searchsorted(pof, np.arange(len(hdr) + 1))
            group = []
            for p, (L, enc, bot, top) in enumerate(hdr):
                sv = v[bounds[p]:bounds[p + 1]].copy()
                st = (tri[starts[p]:starts[p + 1]] - bounds[p]).astype(np.int32).copy()
                group.append(dict(n=L, enc=enc, bot=bot, top=top, v=sv, t=st))
            out.append(group)
    return out


def write_khk2(path, cells):
    non_empty = [g for g in cells if len(g) > 0]
    total = sum(len(g) for g in non_empty)
    tmp = path.with_name(path.name + ".khk2.tmp")
    with tmp.open("wb") as f:
        f.write(b"KHK2")
        f.write(struct.pack("<ii", len(non_empty), total))
        for g in non_empty:
            f.write(struct.pack("<i", len(g)))
            vs, ts = [], []
            off = 0
            for p in g:
                v, t = p["v"].astype("<f4"), p["t"].astype("<i4")
                f.write(struct.pack("<iiff", len(v), int(p["enc"]), float(v[:, 1].min()), float(v[:, 1].max())))
                vs.append(v)
                ts.append(t + off)
                off += len(v)
            vv = np.vstack(vs)
            tt = np.vstack(ts).reshape(-1)
            f.write(struct.pack("<ii", len(vv), len(tt)))
            vv.tofile(f)
            tt.tofile(f)
    os.replace(tmp, path)


def hull2d(xz):
    u = np.unique(np.round(xz, 2), axis=0)
    if len(u) < 3:
        return None
    try:
        h = ConvexHull(u)
        p = Polygon(u[h.vertices])
        return p if p.is_valid and p.area > 1e-3 else p.buffer(0)
    except Exception:
        return Polygon(u).convex_hull.buffer(0)


def vertical_ray_hits(tri_v0, e1, e2, px, pz):
    x0, z0 = tri_v0[:, 0], tri_v0[:, 2]
    a11, a12 = e1[:, 0], e2[:, 0]
    a21, a22 = e1[:, 2], e2[:, 2]
    det = a11 * a22 - a12 * a21
    valid = np.abs(det) > 1e-9
    inv = np.zeros_like(det)
    inv[valid] = 1.0 / det[valid]
    dx, dz = px - x0, pz - z0
    u = (dx * a22 - a12 * dz) * inv
    w = (a11 * dz - dx * a21) * inv
    inside = valid & (u >= -1e-4) & (w >= -1e-4) & (u + w <= 1.0001)
    y = tri_v0[:, 1] + u * e1[:, 1] + w * e2[:, 1]
    return y[inside]


def deck_height(s, structs):
    for st, en, rise, ramp, _ in structs:
        d = min(s - st, en - s)
        if d >= 0:
            span = min(ramp, 145.0) if rise < -10 else ramp
            t = max(0.0, min(1.0, d / max(1e-3, span)))
            sm = t * t * (3 - 2 * t)
            return 5.0 + rise * sm
    return 5.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src-routes", required=True)
    ap.add_argument("--out-routes", required=True)
    ap.add_argument("--work", required=True, help="scratch dir for intermediates and summary")
    args = ap.parse_args()

    src = Path(args.src_routes)
    dst = Path(args.out_routes)
    work = Path(args.work)
    dst.mkdir(parents=True, exist_ok=True)
    work.mkdir(parents=True, exist_ok=True)

    # Populate dst with hardlinks/symlinks for all entries so nothing from source is mutated in place.
    for entry in src.iterdir():
        target = dst / entry.name
        if target.exists() or target.is_symlink():
            continue
        if entry.is_dir():
            import subprocess
            r = subprocess.run(["cmd", "/c", "mklink", "/J", str(target.resolve().parent / target.name), str(entry.resolve())], capture_output=True)
            if r.returncode != 0:
                raise RuntimeError(f"mklink junction failed for {target}: {r.stderr} {r.stdout}")
        else:
            os.link(entry, target)

    def atomic_write_bytes(path, data):
        tmp = path.with_name(path.name + ".building.tmp")
        tmp.write_bytes(data)
        os.replace(tmp, path)

    def atomic_write_text(path, text):
        tmp = path.with_name(path.name + ".building.tmp")
        tmp.write_text(text, encoding="utf-8")
        os.replace(tmp, path)

    rc = np.loadtxt(src / "road-centres.csv", delimiter=",")
    n_old = len(rc)
    rc_closed = np.vstack([rc, rc[:1]])
    seg_old = np.linalg.norm(np.diff(rc_closed, axis=0), axis=1)
    cum_old = np.concatenate([[0], np.cumsum(seg_old)])

    def old_pos(s):
        arr = np.asarray(s, dtype=float)
        f = np.mod(arr, OLD_L) / OLD_L * n_old
        i = np.floor(f).astype(int) % n_old
        a = (f - np.floor(f))[..., None]
        return rc[i] * (1.0 - a) + rc[(i + 1) % n_old] * a

    hk_a = old_pos(np.array([HK_WIN[0]]))[0]
    hk_b = old_pos(np.array([HK_WIN[1]]))[0]
    wh_a = old_pos(np.array([WH_WIN[0]]))[0]
    wh_b = old_pos(np.array([WH_WIN[1]]))[0]

    def smooth_poly_from_curve(curve_path, a, b, fallback_ctrl):
        if curve_path.exists():
            c = np.load(curve_path)
            c[0] = a
            c[-1] = b
            return c
        return hermite_curve(a, b, fallback_ctrl)

    hk_curve = smooth_poly_from_curve(work / "hk_curve.npy", hk_a, hk_b, HKCEC_CURVE)
    wh_curve = smooth_poly_from_curve(work / "wh_curve.npy", wh_a, wh_b, WHEEL_CTRL)

    # Build ordered closed sequence starting at wh_b (s=265).
    s_old_idx = np.arange(n_old) * (OLD_L / n_old)
    mask_k1 = (s_old_idx > WH_WIN[1] + 1e-3) & (s_old_idx < HK_WIN[0] - 1e-3)
    mask_k2 = (s_old_idx > HK_WIN[1] + 1e-3) & (s_old_idx < WH_WIN[0] - 1e-3)
    seq = [wh_b]
    seq.extend(rc[mask_k1])
    seq.extend(hk_curve)  # starts at hk_a near end of kept1
    seq.extend(rc[mask_k2])
    seq.extend(wh_curve[:-1])  # ends at wh_a near end of kept2; loop closes to wh_b
    seq_arr = np.array(seq, dtype=float)
    keep = np.concatenate([[True], np.linalg.norm(np.diff(seq_arr, axis=0), axis=1) > 0.35])
    seq_arr = seq_arr[keep]
    # close loop
    closed = np.vstack([seq_arr, seq_arr[:1]])
    seg = np.linalg.norm(np.diff(closed, axis=0), axis=1)
    cum = np.concatenate([[0], np.cumsum(seg)])
    l_arc = float(cum[-1])

    n_new = int(round(l_arc / 2.0))
    for _ in range(4):
        ss = np.linspace(0, l_arc, n_new, endpoint=False)
        new_rc = np.column_stack([np.interp(ss, cum, closed[:, 0]), np.interp(ss, cum, closed[:, 1])])
        nc_closed = np.vstack([new_rc, new_rc[:1]])
        nseg = np.linalg.norm(np.diff(nc_closed, axis=0), axis=1)
        l_chord = float(nseg.sum())
        n_check = int(round(l_chord / 2.0))
        if n_check == n_new:
            break
        n_new = n_check
    l_new = float(l_chord)
    ds_new = l_new / n_new

    def new_pos(s):
        arr = np.asarray(s, dtype=float)
        f = np.mod(arr, l_new) / l_new * n_new
        i = np.floor(f).astype(int) % n_new
        a = (f - np.floor(f))[..., None]
        return new_rc[i] * (1.0 - a) + new_rc[(i + 1) % n_new] * a

    # Project arbitrary XY points onto new_rc polyline -> exact runtime station s.
    ab_new = np.roll(new_rc, -1, axis=0) - new_rc
    l2_new = np.maximum((ab_new ** 2).sum(1), 1e-12)
    new_poly_tree = cKDTree(np.vstack([new_rc, new_rc[:1]]))  # node tree for candidate segments below

    def project_new_station(pts):
        pts = np.asarray(pts, dtype=float)
        out_s = np.zeros(len(pts))
        out_d = np.zeros(len(pts))
        for st in range(0, len(pts), 1000):
            q = pts[st:st + 1000]
            # candidate nearest vertices via cKDTree to narrow segments
            _, vi = new_poly_tree.query(q, k=8)
            cand_s = np.zeros((len(q), 0), dtype=int)
            best_d2 = np.full(len(q), 1e18)
            best_s = np.zeros(len(q))
            for k in range(8):
                for dj in (-1, 0):
                    j = np.mod(vi[:, k] + dj, n_new)
                    a = new_rc[j]; ab = ab_new[j]
                    t = np.clip(((q[:, 0] - a[:, 0]) * ab[:, 0] + (q[:, 1] - a[:, 1]) * ab[:, 1]) / l2_new[j], 0, 1)
                    px = a[:, 0] + ab[:, 0] * t; pz = a[:, 1] + ab[:, 1] * t
                    d2 = (q[:, 0] - px) ** 2 + (q[:, 1] - pz) ** 2
                    sval = ((j + t) / n_new) * l_new
                    better = d2 < best_d2
                    best_d2 = np.where(better, d2, best_d2)
                    best_s = np.where(better, sval, best_s)
            out_s[st:st + len(q)] = best_s % l_new
            out_d[st:st + len(q)] = np.sqrt(best_d2)
        return out_s, out_d

    # Dense station mapping old_s -> new_s, monotonic on circle starting at sB_wh.
    u_grid = np.linspace(WH_WIN[1], WH_WIN[1] + OLD_L, 20001)
    p_grid = old_pos(np.mod(u_grid, OLD_L))
    v_raw, _ = project_new_station(p_grid)
    # unwrap starting near raw first value
    v_unw = np.unwrap(v_raw / l_new * 2 * math.pi) / (2 * math.pi) * l_new
    v_unw = np.maximum.accumulate(v_unw)

    def map_s(s_old):
        arr = np.asarray(s_old, dtype=float)
        u = WH_WIN[1] + np.mod(arr - WH_WIN[1], OLD_L)
        v = np.interp(u, u_grid, v_unw)
        return (v % l_new).tolist() if arr.ndim > 0 else float(v % l_new)

    # Write primary route files
    atomic_write_text(dst / "road-centres.csv", "".join(f"{x:.5f},{z:.5f}\n" for x, z in new_rc))
    atomic_write_text(dst / "victoria-harbour.path", "".join(f"{x:.5f},{z:.5f}\n" for x, z in new_rc))

    # Structures remap and geometry preservation audit
    structs_old = []
    for row in (src / "central-structures.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        if len(f) == 5:
            structs_old.append((float(f[0]), float(f[1]), float(f[2]), float(f[3]), f[4]))
    structs_new = []
    struct_report = []
    for a, b, rise, ramp, name in structs_old:
        an, bn = map_s(a), map_s(b)
        # ensure positive span on circle
        if bn <= an:
            bn += l_new
        # sample deviation along unwrapped new span
        us = np.linspace(0, 1, 41)
        s_old_u = np.linspace(a, b, 41)
        s_new_raw = np.array(map_s(s_old_u))
        rel = np.mod(s_new_raw - an + l_new * 0.5, l_new) - l_new * 0.5
        s_n_u = an + np.maximum.accumulate(rel - rel[0] + 0.0)
        # enforce start exactly an via offsets relative first mapped point
        s_n_u = an + np.maximum.accumulate(np.concatenate([[0.0], np.diff(np.unwrap(np.array(s_new_raw) / l_new * 2 * math.pi) / (2 * math.pi) * l_new)]))
        p_o = old_pos(np.mod(s_old_u, OLD_L))
        p_n = new_pos(np.mod(s_n_u, l_new))
        dev = np.hypot(p_n[:, 0] - p_o[:, 0], p_n[:, 1] - p_o[:, 1])
        dev_start = float(np.hypot(*(new_pos(an) - old_pos(a))))
        bn_u = an + ((bn - an) % l_new)
        dev_end = float(np.hypot(*(new_pos(bn_u) - old_pos(b))))
        structs_new.append((an % l_new, bn_u % l_new, rise, ramp, name))
        struct_report.append(dict(name=name, start_old=a, end_old=b, start_new=an % l_new,
                                  end_new=bn_u % l_new, max_dev_m=float(dev.max()),
                                  start_dev_m=dev_start, end_dev_m=dev_end))
    atomic_write_text(dst / "central-structures.csv", "".join(
        f"{a:.6f},{b:.6f},{rise},{ramp},{name}\n" for a, b, rise, ramp, name in structs_new))
    structs_new_unwrapped = []
    for a, b, rise, ramp, name in structs_new:
        bn = b if b > a else b + l_new
        structs_new_unwrapped.append((a, bn, rise, ramp, name))

    # Widening spans remap via old midpoints/endpoints -> new s
    old_wid = [(30, 256), (586, 1034), (1108, 1582), (1642, 2236), (2344, 2976), (3018, 3132), (3286, 3406),
               (3884, 5102), (7150, 7652), (7692, 7842), (7950, 8136), (8266, 9108), (9416, 9730), (9776, 9924),
               (9966, 10270), (10600, 11058), (11422, 11648), (11698, 12196), (12232, 12358), (12516, 12704),
               (13386, 14620), (14940, 16134), (18318, 18786)]
    new_wid = []
    for x0, x1 in old_wid:
        n0, n1 = map_s(x0), map_s(x1)
        span_len = (n1 - n0) % l_new
        if span_len > l_new * 0.5 or span_len < 40:
            continue
        new_wid.append((n0, n1))
    new_wid.sort(key=lambda t: t[0])

    # Night road profile (width/lanes) remapped from geographic positions on kept slices, smoothed
    nr = np.loadtxt(src / "night-road.csv", delimiter=",")
    nr_n = len(nr)
    old_nr_cum = np.arange(nr_n + 1) * (OLD_L / nr_n)
    old_w = nr[:, 1]; old_l = nr[:, 2]
    pos_ns = new_pos(np.array([l_new * i / nr_n for i in range(nr_n)]))
    ab_old = np.roll(rc, -1, axis=0) - rc
    l2_old = np.maximum((ab_old ** 2).sum(1), 1e-12)
    old_tree = cKDTree(rc)
    eq_old_s = np.zeros(nr_n)
    for k, p in enumerate(pos_ns):
        _, vi = old_tree.query(p, k=6)
        best_d = 1e18; best_s = 0.0
        for j in vi:
            a = rc[j]; ab = ab_old[j]
            t = np.clip(np.dot(p - a, ab) / l2_old[j], 0, 1)
            q = a + ab * t
            d = np.linalg.norm(p - q)
            if d < best_d:
                best_d = d
                best_s = (j + t) * (OLD_L / n_old)
        eq_old_s[k] = best_s
    # where position matches old route (kept slices), use old station; else fallback nearest
    w_col = np.interp(eq_old_s, np.arange(nr_n) * (OLD_L / nr_n), old_w)
    l_col = np.interp(eq_old_s, np.arange(nr_n) * (OLD_L / nr_n), old_l)
    # blend new inserted intervals with 7.18m 3-lane default where projection distance to old route large
    # compute distance to old polyline via vertex approx (max 2m error ok for mask threshold 8m)
    dist_old_v = old_tree.query(pos_ns)[0]
    new_seg = dist_old_v > 8.0
    w_col[new_seg] = 7.18
    l_col[new_seg] = 3
    w_smooth = gaussian_filter1d(w_col, 14, mode="wrap")
    l_smooth = np.clip(np.rint(gaussian_filter1d(l_col, 10, mode="wrap")), 2, 5).astype(int)
    w_smooth = np.clip(w_smooth, 5.4, 11.0)
    atomic_write_text(dst / "night-road.csv", "".join(f"{l_new * i / nr_n:.5f},{w:.5f},{int(l)}\n" for i, (w, l) in enumerate(zip(w_smooth, l_smooth))))

    # Remap other station CSVs
    # road-surface.csv
    rs_rows = []
    for row in (src / "road-surface.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        if len(f) == 3:
            a = map_s(float(f[0])); b = map_s(float(f[1]))
            span = (b - a) % l_new
            if span > l_new * 0.6 or span < 1.0:
                continue
            rs_rows.append((a, (a + span) % l_new, f[2]))
    atomic_write_text(dst / "road-surface.csv", "".join(f"{a:.3f},{b:.3f},{c}\n" for a, b, c in rs_rows))

    # junctions.csv
    junc_old = [float(x.strip()) for x in (src / "junctions.csv").read_text().splitlines() if x.strip()]
    junc_new = sorted(set(int(round(map_s(s))) for s in junc_old))
    atomic_write_text(dst / "junctions.csv", "".join(f"{int(s % l_new)}\n" for s in junc_new))

    # frontage.csv: remap station col1 only, keep world XY and other columns untouched
    fr_lines = []
    for row in (src / "frontage.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        if len(f) >= 2:
            f[1] = f"{int(round(map_s(float(f[1]))) % int(round(l_new))):d}"
        fr_lines.append(",".join(f))
    atomic_write_text(dst / "frontage.csv", "\n".join(fr_lines) + "\n")

    # pavement-infill.csv: f[5] is station key used for HalfWidthAt(key); local-trees.csv f[4] is angle (leave untouched).
    pi_lines = []
    for row in (src / "pavement-infill.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        if len(f) >= 6:
            s_arr, _ = project_new_station(np.array([[float(f[0]), float(f[1])]]))
            f[5] = f"{float(s_arr[0]) % l_new:.4f}"
        pi_lines.append(",".join(f))
    atomic_write_text(dst / "pavement-infill.csv", "\n".join(pi_lines) + "\n")

    # Parse new halfwidth/deck profile in Python for cleanup
    nr_new = np.loadtxt(dst / "night-road.csv", delimiter=",")
    structs_clean = []
    for row in (dst / "central-structures.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        structs_clean.append((float(f[0]), float(f[1]), float(f[2]), float(f[3]), f[4]))

    def hw_at(s):
        # approximate road width from new profile + widening
        i = int((s % l_new) * nr_n / l_new) % nr_n
        w = float(nr_new[i, 1])
        st = l_new * i / nr_n
        for x0, x1 in new_wid:
            if st < x0: break
            if st > x1: continue
            edge = min(st - x0, x1 - st)
            t = max(0.0, min(1.0, edge / 38.0))
            w += 0.5 * (t * t * (3 - 2 * t))
            break
        for a, b, rise, ramp, name in structs_new_unwrapped:
            if rise < 0:
                rel = (s - a) % l_new
                if rel <= (b - a) + 35.0:
                    return min(w, 5.5 if name.startswith("西") else 3.65)
        return w

    surf_s = []
    for s in np.linspace(0, l_new, n_new, endpoint=False):
        dy = deck_height(s, structs_new_unwrapped)
        if abs(dy - 5.0) < 2.0:
            surf_s.append(s)
    surf_pts = new_pos(np.array(surf_s))
    surf_tree = cKDTree(surf_pts)
    surf_hw = np.array([hw_at(s) for s in surf_s])

    # OSM streets geometry for side-road carriageway test and masks
    hk_root = src.parent
    G_cache = Path(__file__).resolve().parents[4] / "art_sources/hongkong_reference/district_geom.pkl"
    G = pickle.load(G_cache.open("rb"))
    osm_lines = [LineString(p) for p in G["streets"] if len(p) >= 2]
    osm_tree = STRtree(osm_lines)

    # Kowloon cleanup
    k_cells = load_khk2(src / "kowloon.bin")
    flat = []
    for ci, g in enumerate(k_cells):
        for pi, p in enumerate(g):
            flat.append((ci, pi, p))
    boxes = np.array([[*p["v"].min(0), *p["v"].max(0)] for _, _, p in flat])
    # large grounded footprints for isolation test
    big_polys = []
    for idx, (ci, pi, p) in enumerate(flat):
        mn, mx = boxes[idx][:3], boxes[idx][3:]
        if mn[1] < 6.5 and max(mx[0] - mn[0], mx[2] - mn[2]) >= 14.0:
            bp = hull2d(p["v"][:min(len(p["v"]), 2000)][:, ::2])
            if bp is not None and bp.area > 30:
                big_polys.append(bp)
    # add landmark ground footprints from cached exact footprints
    lm_cache = Path(__file__).resolve().parents[4] / "art_sources/hongkong_reference/landmark_exact_footprints.pkl"
    if lm_cache.exists():
        for v in pickle.load(lm_cache.open("rb")).values():
            big_polys.append(v["ground"])
    big_tree = STRtree(big_polys)

    part_info = []
    for idx, (ci, pi, p) in enumerate(flat):
        v = p["v"]
        mn, mx = boxes[idx][:3], boxes[idx][3:]
        wx, wz, hh = float(mx[0] - mn[0]), float(mx[2] - mn[2]), float(mx[1] - mn[1])
        base = v[v[:, 1] <= mn[1] + max(0.6, 0.12 * hh)][:, ::2]
        hp = hull2d(base if len(base) >= 3 else v[:, ::2])
        area = float(hp.area) if hp is not None else 0.0
        cx, cz = (float((mn[0] + mx[0]) / 2), float((mn[2] + mx[2]) / 2))
        part_info.append(dict(idx=idx, wx=wx, wz=wz, h=hh, miny=float(mn[1]), maxy=float(mx[1]),
                              area=area, poly=hp, cx=cx, cz=cz))

    # Support rays for elevated parts
    t_box_tree = STRtree([sh.box(b[0], b[2], b[3], b[5]) for b in boxes])
    all_part_tris = [None] * len(flat)
    for idx, (_, _, p) in enumerate(flat):
        all_part_tris[idx] = p["v"][p["t"]]  # (nt,3,3) float32

    k_to_remove = set()
    removed_reasons = {"explicit": 0, "tiny_isolated": 0, "route_intrude": 0, "pancake": 0, "float_frag": 0}
    floating_check_stats = dict(checked=0, unsupported=0)

    for info in part_info:
        k = info["idx"]
        wx, wz, hh, mn_y, mx_y, area = info["wx"], info["wz"], info["h"], info["miny"], info["maxy"], info["area"]
        hp = info["poly"]
        cx, cz = info["cx"], info["cz"]
        ds_route = float(surf_tree.query([cx, cz])[0])
        hw_near = float(surf_hw[int(surf_tree.query([cx, cz])[1])])
        remove_reason = None
        if k in EXPLICIT_BAD_KOWLOON:
            remove_reason = "explicit"
        elif hh < 0.45 and area < 100.0:
            remove_reason = "pancake"
        elif mn_y < 5.8 and hh < 7.5 and max(wx, wz) < 10.0 and area < 45.0:
            # distance to larger buildings/landmarks
            d_big = 99.0
            if hp is not None and hp.area > 0:
                cand = big_tree.query(hp, predicate="dwithin", distance=8.0)
                for j in cand:
                    d_big = min(d_big, hp.distance(big_polys[j]))
            # OSM side street carriageway
            in_osm = False
            for j in osm_tree.query(Point(cx, cz).buffer(6.0)):
                if Point(cx, cz).distance(osm_lines[j]) < 4.3:
                    in_osm = True
                    break
            intrude = ds_route < hw_near + 1.8
            if d_big > 1.6 or in_osm or intrude:
                remove_reason = "tiny_isolated"
        if remove_reason is None and ds_route < hw_near + 2.0 and mn_y < 9.0 and mx_y > 5.6 and (area < 120 or max(wx, wz) < 24):
            remove_reason = "route_intrude"

        # Support test for floating small/medium fragments
        if remove_reason is None and mn_y > 8.0 and hp is not None and hp.area >= 0.5 and (max(wx, wz) < 32 or area < 900):
            floating_check_stats["checked"] += 1
            minx, minz, maxx, maxz = hp.bounds
            span = max(maxx - minx, maxz - minz)
            step = max(1.2, span / 5.0)
            xs = np.arange(minx + step * 0.2, maxx, step)
            zs = np.arange(minz + step * 0.2, maxz, step)
            if len(xs) and len(zs):
                GX, GZ = np.meshgrid(xs, zs)
                spts = sh.points(np.column_stack([GX.ravel(), GZ.ravel()]))
                sxy = np.asarray(sh.get_coordinates(spts[sh.contains(hp, spts)]))
                if len(sxy) == 0:
                    sxy = np.array([[hp.centroid.x, hp.centroid.y]])
                best_under = np.full(len(sxy), GROUND, dtype=float)
                nb_idx = t_box_tree.query(hp.buffer(1.0), predicate="intersects")
                tv_list = []
                for j in nb_idx:
                    if j == k: continue
                    bj = boxes[j]
                    if bj[4] < mn_y - 0.08 or bj[1] > mn_y + 0.3: continue
                    tj = all_part_tris[j]
                    keep = tj[:, :, 1].min(1) <= mn_y + 0.05
                    tv = tj[keep]
                    if len(tv):
                        kb = (tv[:, :, 0].max(1) >= minx - 1) & (tv[:, :, 0].min(1) <= maxx + 1) & \
                             (tv[:, :, 2].max(1) >= minz - 1) & (tv[:, :, 2].min(1) <= maxz + 1)
                        tv_list.append(tv[kb])
                tv = np.concatenate(tv_list) if tv_list else np.zeros((0, 3, 3), dtype=np.float32)
                tv0 = tv[:, 0]; e1 = tv[:, 1] - tv[:, 0]; e2 = tv[:, 2] - tv[:, 0]
                for si, (px, pz) in enumerate(sxy):
                    if len(tv0):
                        ys = vertical_ray_hits(tv0, e1, e2, px, pz)
                        ys = ys[ys <= mn_y - 0.06]
                        if len(ys):
                            best_under[si] = max(best_under[si], float(ys.max()))
                gaps = mn_y - best_under
                gap_med = float(np.median(gaps))
                unsup = float(np.mean(gaps > 2.5))
                if gap_med >= 3.0 and unsup >= 0.70:
                    remove_reason = "float_frag"
                    floating_check_stats["unsupported"] += 1
        if remove_reason:
            k_to_remove.add(k)
            removed_reasons[remove_reason] += 1

    removed_polys = [(part_info[k]["poly"], part_info[k]["miny"], part_info[k]["maxy"])
                     for k in k_to_remove if part_info[k]["poly"] is not None]
    rem_tree = STRtree([r[0] for r in removed_polys]) if removed_polys else None

    new_k_cells = []
    # rebuild using sequential iterator
    new_k_cells = []
    k_cursor = 0
    for ci, g in enumerate(k_cells):
        ng = []
        for p in g:
            if k_cursor not in k_to_remove:
                ng.append(p)
            k_cursor += 1
        new_k_cells.append(ng)
    write_khk2(dst / "kowloon.bin", new_k_cells)

    # Interiors cleanup: remove volumes belonging to removed parts, tiny or inside new surface carriageway
    i_cells = load_khk2(src / "interiors.bin")
    new_i_cells = []
    interiors_removed = 0
    for g in i_cells:
        ng = []
        for p in g:
            v = p["v"]
            mn_y = float(v[:, 1].min()); mx_y = float(v[:, 1].max())
            cx, cz = float(v[:, 0].mean()), float(v[:, 2].mean())
            pt = Point(cx, cz)
            drop = False
            if rem_tree is not None:
                for j in rem_tree.query(pt.buffer(1.2), predicate="intersects"):
                    rp, ry0, ry1 = removed_polys[j]
                    if rp.buffer(0.8).contains(pt) and mn_y <= ry1 + 1.0 and mx_y >= ry0 - 1.0:
                        drop = True
                        break
            u = np.unique(np.round(v[:, ::2], 2), axis=0)
            iarea = MultiPoint(u).convex_hull.area if len(u) >= 3 else 0.0
            if iarea < 1.5:
                drop = True
            ds_route = float(surf_tree.query([cx, cz])[0])
            if ds_route < hw_at(0.0) + 0.5 and mn_y < 6.0:
                # query local halfwidth via nearest surface sample
                j = int(surf_tree.query([cx, cz])[1])
                if ds_route < float(surf_hw[j]) + 0.5 and mn_y < 6.2:
                    drop = True
            if drop:
                interiors_removed += 1
            else:
                ng.append(p)
        new_i_cells.append(ng)
    write_khk2(dst / "interiors.bin", new_i_cells)

    # HKD1 visible masks cleanup (Y-aware new surface corridor)
    sv = np.fromfile(src / "street-visible.bin", dtype=np.uint8).copy()
    old_sv_visible = int((sv > 0).sum())
    # surface corridor union of buffered segments along surface route points
    corridor_polys = [sh.box(p[0] - 12, p[1] - 12, p[0] + 12, p[1] + 12) for p in []]  # unused
    # Use distance from polygon representative boundary to route samples via buffered line string of surface path pieces:
    # Simpler: for each candidate near route, check min distance from polygon to nearest surface route point vs halfwidth.
    with (src / "night-district.bin").open("rb") as f:
        f.read(4)
        nd = struct.unpack("<i", f.read(4))[0]
        mask_out = bytearray(sv)
        reasons_d = dict(tiny=0, sliver=0, osm_road=0, new_route=0)
        for i in range(nd):
            hh, st, sty, pal, n = struct.unpack("<ffBBH", f.read(12))
            pts = np.frombuffer(f.read(n * 8), "<f4").reshape(-1, 2)
            if mask_out[i] == 0:
                continue
            poly = Polygon(pts).buffer(0)
            if poly.is_empty:
                mask_out[i] = 0; reasons_d["tiny"] += 1; continue
            minr = poly.minimum_rotated_rectangle
            cs = np.asarray(minr.exterior.coords)[:4]
            sides = np.linalg.norm(np.diff(np.vstack([cs, cs[0]]), axis=0), axis=1)[:2]
            mn_side, mx_side = float(min(sides)), float(max(sides))
            area = float(poly.area)
            asp = mx_side / max(0.05, mn_side)
            drop_reason = None
            if area < 35.0 or (mn_side < 2.3 and area < 80.0) or (hh < 3.6 and area < 65.0):
                drop_reason = "tiny"
            elif (asp > 14 and mn_side < 3.0) or hh > 14.0 * math.sqrt(max(1.0, area)):
                drop_reason = "sliver"
            else:
                # OSM side street overlap for small/low buildings
                if hh < 9.0 or area < 120.0:
                    osm_ov = 0.0
                    for j in osm_tree.query(poly, predicate="intersects"):
                        sw = LineString(G["streets"][j]).buffer(4.2).intersection(poly).area
                        osm_ov = max(osm_ov, sw)
                    if osm_ov > 0.12 * area:
                        drop_reason = "osm_road"
                if drop_reason is None:
                    c = poly.centroid
                    ds = float(surf_tree.query([c.x, c.y])[0])
                    if ds < 90.0:
                        j = int(surf_tree.query([c.x, c.y])[1])
                        # polygon distance to nearest surface route sample vs halfwidth + 1.4
                        # use segment polyline distance via STRtree on nearby surface points buffered by hw
                        for di in range(max(0, j - 8), min(len(surf_pts), j + 9)):
                            d_poly_pt = poly.distance(Point(surf_pts[di]))
                            if d_poly_pt < float(surf_hw[di]) + 1.4:
                                drop_reason = "new_route"
                                break
            if drop_reason:
                mask_out[i] = 0
                reasons_d[drop_reason] += 1
    atomic_write_bytes(dst / "street-visible.bin", bytes(mask_out))
    atomic_write_bytes(dst / "district-visible.bin", bytes(mask_out))
    new_sv_visible = int(sum(1 for b in mask_out if b))

    # Best view stations for landmarks / captions / harbour-views.csv
    view_rows = []
    for row in (src / "harbour-views.csv").read_text(encoding="utf-8").splitlines():
        f = row.split(",")
        if len(f) >= 7:
            view_rows.append(f)

    structs_for_tunnel = [(a, (b if b > a else b + l_new), r, rp, nm) for a, b, r, rp, nm in structs_clean]
    def in_tunnel(s):
        for a, b, rise, ramp, nm in structs_for_tunnel:
            if rise < 0 and a - 10 <= s <= b:
                return True
        return False

    s_candidates = np.linspace(0, l_new, 4000, endpoint=False)
    pos_c = new_pos(s_candidates)
    tan_c = new_pos(s_candidates + 8.0) - new_pos(s_candidates - 8.0)
    tan_c /= np.maximum(np.linalg.norm(tan_c, axis=1)[:, None], 1e-9)

    def best_view_s(tx, tz, prefer_close=False):
        vx = tx - pos_c[:, 0]; vz = tz - pos_c[:, 1]
        d = np.hypot(vx, vz)
        cosang = (vx * tan_c[:, 0] + vz * tan_c[:, 1]) / np.maximum(1e-6, d)
        ang = np.degrees(np.arccos(np.clip(cosang, -1, 1)))
        in_tun = np.array([in_tunnel(float(s)) for s in s_candidates])
        # Prefer landmark ahead within 35 deg, close range 25-230m, outside tunnel
        score = np.where(in_tun, 10000.0, 0.0) + d * (0.9 if prefer_close else 1.2) + ang * 3.5
        # penalize very close where roof won't fit (<28m) mildly
        score += np.where(d < 28, (28 - d) * 5.0, 0.0)
        i = int(np.argmin(score))
        return float(s_candidates[i]), float(d[i]), float(ang[i])

    out_views = []
    lm_target_by_key = {}
    for f in view_rows:
        key = f[0]
        tx, tz = float(f[2]), float(f[3])
        prefer_close = key in ("hkcec", "observation_wheel")
        s_best, d_best, ang_best = best_view_s(tx, tz, prefer_close)
        f[1] = f"{s_best:.1f}"
        if key == "hkcec":
            f[4] = "36.0"  # target Y so curved facade + roof crown both sit in frame
        elif key == "observation_wheel":
            f[4] = "34.0"  # near wheel hub height
        out_views.append(",".join(f))
        lm_target_by_key[key] = (s_best, tx, tz, f[4])
    atomic_write_text(dst / "harbour-views.csv", "\n".join(out_views) + "\n")

    # Named caption list for HongKongExperience: preserve old order and names, use best view stations
    old_names = ["國際金融中心一期"]  # not used; explicit mapping below with Chinese names from source
    old_hk_names = [
        ("ifc1", "国际金融中心一期"), ("the_center", "中环中心"), ("jardine", "怡和大厦"),
        ("hsbc", "汇丰总行"), ("cheung_kong", "长江集团中心"), ("boc", "中银大厦"),
        ("lippo_t1", "力宝中心"), ("hopewell", "合和中心"), ("central_plaza", "中环广场"),
        ("hkcec", "香港会议展览中心"), ("cultural_centre", "香港文化中心"), ("clock_tower", "尖沙咀钟楼"),
        ("xiqu_centre", "戏曲中心"), ("langham_place", "朗豪坊"), ("icc", "环球贸易广场"),
        ("m_plus", "M+ 博物馆"), ("palace_museum", "香港故宫文化博物馆"), ("ifc2", "国际金融中心二期"),
        ("observation_wheel", "中环摩天轮"),
    ]
    harbour_names_new = []
    for k, label in old_hk_names:
        if k in lm_target_by_key:
            s_best = lm_target_by_key[k][0]
        else:
            # find closest landmark row by name? use old mapped s fallback
            s_best = 0.0
        harbour_names_new.append((s_best, label))

    checkpoints_old = [1680.0, 3040.0, 4150.0, 8460.0, 11980.0, 13980.0, 15200.0]
    checkpoints_new = []
    for s in checkpoints_old:
        ns = map_s(s)
        # nudge out of tunnels if needed
        for _ in range(30):
            if not in_tunnel(ns):
                break
            ns = (ns + 25.0) % l_new
        checkpoints_new.append(ns)

    # Summary for C# code constants and audits
    summary = dict(
        l_new=l_new, n_new=n_new, ds_new=ds_new, l_arc=l_arc,
        old_l=OLD_L, old_n=n_old,
        checkpoints_new=[round(s, 1) for s in checkpoints_new],
        widening_new=[(round(a, 1), round(b, 1)) for a, b in new_wid],
        structures=struct_report,
        landmarks_view={k: dict(s=round(v[0], 1), dist=round(math.hypot(v[1] - float(new_pos(v[0])[0]), v[2] - float(new_pos(v[0])[1])), 1)) for k, v in lm_target_by_key.items()},
        harbour_names=[(round(s, 1), label) for s, label in harbour_names_new],
        cleanup=dict(kowloon_removed=len(k_to_remove), reasons=removed_reasons,
                     interiors_removed=interiors_removed, sv_visible_old=old_sv_visible,
                     sv_visible_new=new_sv_visible, mask_reasons=reasons_d,
                     floating=floating_check_stats),
    )
    (work / "route_build_summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    pickle.dump(dict(l_new=l_new, l_old=OLD_L, n_new=n_new, n_old=n_old, new_rc=new_rc,
                     map_s_table=(u_grid, v_unw), old_rc=rc),
                open(work / "route_mapping.pkl", "wb"))
    print(json.dumps(summary, indent=2, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    main()
