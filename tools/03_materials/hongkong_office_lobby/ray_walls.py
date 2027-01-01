"""Fast vectorized 3D segment-triangle ray queries against actual scene wall geometry.

Includes:
  - kowloon.bin upright wall triangles with exact KHK2 part seed & part height (KowloonMesh filter abs(ny)<=0.72)
  - night-district.bin visible HKD1 wall quads (BuildTowers exact ring walls, buildingKey seed)
  - interiors.bin upright wall triangles (obstacle-only for sightlines)
  - landmark_runtime_truth.csv runtime AABB walls (obstacle-only)
  - curbside-shops.csv module volumes (HongKongGroundFloor box footprints, obstacle-only)
"""
import math
import os
import struct

import numpy as np


class WallSoup:
    CELL = 12.0

    def __init__(self):
        self.V = None
        self.seeds = None
        self.ph = None
        self.src = None
        self.grid = {}
        self._built = False

    def add_tris(self, tris, seeds, ph, src_code):
        tris = np.asarray(tris, dtype=np.float64).reshape(-1, 3, 3)
        if len(tris) == 0:
            return
        seeds = np.asarray(seeds, dtype=np.float64).reshape(-1)
        ph = np.asarray(ph, dtype=np.float64).reshape(-1)
        src = np.full(len(tris), src_code, dtype=np.int32)
        if self.V is None:
            self.V, self.seeds, self.ph, self.src = tris, seeds, ph, src
        else:
            self.V = np.concatenate([self.V, tris], 0)
            self.seeds = np.concatenate([self.seeds, seeds], 0)
            self.ph = np.concatenate([self.ph, ph], 0)
            self.src = np.concatenate([self.src, src], 0)

    def build_grid(self):
        c = self.CELL
        v = self.V
        n = len(v)
        gx0 = np.floor(v[:, :, 0].min(1) / c).astype(np.int64) - 1
        gx1 = np.floor(v[:, :, 0].max(1) / c).astype(np.int64) + 1
        gz0 = np.floor(v[:, :, 2].min(1) / c).astype(np.int64) - 1
        gz1 = np.floor(v[:, :, 2].max(1) / c).astype(np.int64) + 1
        tid = np.arange(n, dtype=np.int64)
        key_parts, tid_parts = [], []
        mx = int((gx1 - gx0).max()) + 1 if n else 1
        mz = int((gz1 - gz0).max()) + 1 if n else 1
        # loop offsets with vectorized masks; split very wide spans cheaply by clamping span <= 64
        for dx in range(min(mx, 64)):
            m = dx <= (gx1 - gx0)
            if not m.any():
                break
            t_m = tid[m]
            gx_m = gx0[m] + dx
            for dz in range(min(mz, 64)):
                m2 = dz <= (gz1 - gz0)[m]
                if not m2.any():
                    break
                keys = (gx_m[m2] + 2000000) * 20000000 + (gz0[m][m2] + dz + 2000000)
                key_parts.append(keys)
                tid_parts.append(t_m[m2])
        all_keys = np.concatenate(key_parts)
        all_tids = np.concatenate(tid_parts)
        order = np.lexsort((all_tids, all_keys))
        sk = all_keys[order]
        self.sorted_keys = sk
        self.sorted_tids = all_tids[order]
        uk, starts = np.unique(sk, return_index=True)
        ends = np.append(starts[1:], len(sk))
        self.key_map = dict(zip(uk.tolist(), zip(starts.tolist(), ends.tolist())))
        self._built = True

    def segment_hits(self, p0, p1):
        """Return (t_sorted, idx_sorted) of intersections with t in (0.002, 0.998)."""
        p0 = np.asarray(p0, dtype=np.float64)
        p1 = np.asarray(p1, dtype=np.float64)
        c = self.CELL
        x0, x1 = min(p0[0], p1[0]) - 1.5, max(p0[0], p1[0]) + 1.5
        z0, z1 = min(p0[2], p1[2]) - 1.5, max(p0[2], p1[2]) + 1.5
        keys = []
        for gx in range(int(math.floor(x0 / c)), int(math.floor(x1 / c)) + 1):
            for gz in range(int(math.floor(z0 / c)), int(math.floor(z1 / c)) + 1):
                keys.append((gx + 2000000) * 20000000 + (gz + 2000000))
        ids = []
        for k in keys:
            se = self.key_map.get(k)
            if se is not None:
                ids.append(self.sorted_tids[se[0]:se[1]])
        if not ids:
            return np.empty(0), np.empty(0, dtype=np.int64)
        idx = np.unique(np.concatenate(ids))
        tv = self.V[idx]
        e1 = tv[:, 1] - tv[:, 0]
        e2 = tv[:, 2] - tv[:, 0]
        d = p1 - p0
        h = np.cross(np.broadcast_to(d, e1.shape), e2)
        a = (e1 * h).sum(1)
        ok = np.abs(a) > 1e-10
        if not ok.any():
            return np.empty(0), np.empty(0, dtype=np.int64)
        sub = np.nonzero(ok)[0]
        tv, e1, e2, h, a = tv[sub], e1[sub], e2[sub], h[sub], a[sub]
        f = 1.0 / a
        s = p0 - tv[:, 0]
        u = f * (s * h).sum(1)
        q = np.cross(s, e1)
        v = f * (d * q).sum(1)
        t = f * (e2 * q).sum(1)
        hit = (u >= -1e-4) & (v >= -1e-4) & (u + v <= 1.0001) & (t > 0.002) & (t < 0.998)
        if not hit.any():
            return np.empty(0), np.empty(0, dtype=np.int64)
        ti = t[hit]
        ii = idx[sub][hit]
        order = np.argsort(ti)
        return ti[order], ii[order]

    def ray_clear(self, p0, p1, max_frac=0.985):
        t, _ = self.segment_hits(p0, p1)
        return len(t) == 0 or t[0] > max_frac

    def eye_clearance(self, ex, ey, ez, min_dist=2.2):
        """No wall within min_dist horizontally around camera eye."""
        p0 = (ex, ey, ez)
        for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            t, _ = self.segment_hits(p0, (ex + dx * min_dist * 2, ey, ez + dz * min_dist * 2))
            if len(t) and t[0] * min_dist * 2 < min_dist:
                return False
        return True


def load_khk2_wall_soup(bin_path, circ, seed_from_enc=True, src_code=1, max_dist=155.0):
    out = []
    out_seed, out_ph = [], []
    with open(bin_path, "rb") as f:
        assert f.read(4) == b"KHK2"
        cells, _ = struct.unpack("<ii", f.read(8))
        for c in range(cells):
            (nparts,) = struct.unpack("<i", f.read(4))
            hdr = [struct.unpack("<iiff", f.read(16)) for _ in range(nparts)]
            nv, ni = struct.unpack("<ii", f.read(8))
            v = np.frombuffer(f.read(nv * 12), dtype="<f4").reshape(-1, 3)
            tri = np.frombuffer(f.read(ni * 4), dtype="<i4").reshape(-1, 3)
            bounds = np.cumsum([0] + [h[0] for h in hdr])
            part_of_tri = np.searchsorted(bounds[1:], tri[:, 0], side="right")
            for p, (L, enc, bot, top) in enumerate(hdr):
                if L < 6 or top < 6.0 or bot > 30.0:
                    continue
                pv = v[bounds[p]:bounds[p + 1]]
                bx0, bz0 = float(pv[:, 0].min()), float(pv[:, 2].min())
                bx1, bz1 = float(pv[:, 0].max()), float(pv[:, 2].max())
                cx0, cz0 = (bx0 + bx1) * 0.5, (bz0 + bz1) * 0.5
                # rough skip via nearest route point to part center minus half diagonal
                _, jj = circ.tree.query(np.array([[cx0, cz0]])); j = int(jj[0])
                approx_d = math.hypot(cx0 - circ.centres[j][0], cz0 - circ.centres[j][1]) - math.hypot(bx1 - bx0, bz1 - bz0) * 0.5
                if approx_d > max_dist + 45.0:
                    continue
                tsel = tri[part_of_tri == p]
                if len(tsel) == 0:
                    continue
                tv = v[tsel].astype(np.float64)
                fn = np.cross(tv[:, 1] - tv[:, 0], tv[:, 2] - tv[:, 0])
                nl = np.linalg.norm(fn, axis=1)
                up = (nl > 1e-4) & (np.abs(fn[:, 1]) <= nl * 0.72) & (tv[:, :, 1].max(1) > 5.4) & (tv[:, :, 1].min(1) < 45.0)
                if not up.any():
                    continue
                kt = tv[up]
                cen = kt.mean(1)
                _, _, dd, _, _ = circ.project(cen[:, ::2])
                keep = dd < max_dist
                if not keep.any():
                    continue
                kt = kt[keep]
                if seed_from_enc:
                    si = ((-enc - 1) if enc < 0 else enc) % 65521
                    sd = float(np.float32(si / 65521.0))
                else:
                    sd = 0.0
                out.append(kt)
                out_seed.append(np.full(len(kt), sd))
                out_ph.append(np.full(len(kt), max(0.0, top - bot)))
    if not out:
        return np.empty((0, 3, 3)), np.empty(0), np.empty(0)
    return np.concatenate(out, 0), np.concatenate(out_seed, 0), np.concatenate(out_ph, 0)


def build_full_soup(circ, route_dir, ref_dir, curb_rows):
    import hk_common as hc
    soup = WallSoup()
    # 1. kowloon.bin walls (src=1, office seed known)
    v, s, ph = load_khk2_wall_soup(os.path.join(route_dir, "kowloon.bin"), circ, True, 1)
    soup.add_tris(v, s, ph, 1)
    print(f"[ray] kowloon wall tris={len(v)}", flush=True)

    # 2. interiors.bin walls as obstacles (src=4) — limit near route
    int_path = os.path.join(route_dir, "interiors.bin")
    if os.path.exists(int_path):
        v, s, ph = load_khk2_wall_soup(int_path, circ, True, 4, max_dist=135.0)
        soup.add_tris(v, s, ph, 4)
        print(f"[ray] interiors obstacle tris={len(v)}", flush=True)

    # 3. HKD1 visible walls (src=2) exact ring edges from Ground to Ground+h
    vis_path = os.path.join(route_dir, "street-visible.bin")
    vis = np.fromfile(vis_path, dtype=np.uint8)
    _, bk_x, _, _ = hc.load_office_formula()
    tris, seeds, phs = [], [], []
    with open(os.path.join(route_dir, "night-district.bin"), "rb") as fp:
        assert fp.read(4) == b"HKD1"
        cnt = struct.unpack("<i", fp.read(4))[0]
        for i in range(cnt):
            h, st = struct.unpack("<ff", fp.read(8))
            fp.read(2)
            n = struct.unpack("<H", fp.read(2))[0]
            ring = np.frombuffer(fp.read(n * 8), dtype="<f4").reshape(-1, 2).copy()
            if vis[i] == 0:
                continue
            cx, cz = ring[:, 0].mean(), ring[:, 1].mean()
            _, _, dd, _, _ = circ.project(np.array([[cx, cz]]))
            if dd[0] > 155.0:
                continue
            seed = bk_x(ring[0, 0], ring[0, 1])
            yb, yt = hc.GROUND, hc.GROUND + h
            m = len(ring)
            for j in range(m):
                ax, az = ring[j]
                bx, bz = ring[(j + 1) % m]
                a0 = (ax, yb, az)
                a1 = (bx, yb, bz)
                b0 = (ax, yt, az)
                b1 = (bx, yt, bz)
                tris.append([a0, a1, b1])
                tris.append([a0, b1, b0])
                seeds.extend([seed, seed])
                phs.extend([h, h])
    soup.add_tris(np.array(tris, dtype=np.float64).reshape(-1, 3, 3), seeds, phs, 2)
    print(f"[ray] hkd1 wall tris={len(tris)}", flush=True)

    # 4. Landmark AABB walls (src=3 obstacle-only)
    lm_path = os.path.join(ref_dir, "landmark_runtime_truth.csv")
    tris, seeds, phs = [], [], []
    if os.path.exists(lm_path):
        for line in open(lm_path, encoding="utf-8").read().splitlines()[1:]:
            r = line.split(",")
            if len(r) < 9:
                continue
            try:
                x0, y0, z0, x1, y1, z1 = float(r[3]), float(r[4]), float(r[5]), float(r[6]), float(r[7]), float(r[8])
            except ValueError:
                continue
            if x1 - x0 < 1.5 or z1 - z0 < 1.5:
                continue
            cx, cz = (x0 + x1) * 0.5, (z0 + z1) * 0.5
            _, _, dd, _, _ = circ.project(np.array([[cx, cz]]))
            if dd[0] > 165.0:
                continue
            yb = max(hc.GROUND - 0.5, min(y0, hc.GROUND + 0.5))
            corners = [(x0, z0), (x1, z0), (x1, z1), (x0, z1)]
            for j in range(4):
                ax, az = corners[j]
                bx, bz = corners[(j + 1) % 4]
                a0 = (ax, yb, az); a1 = (bx, yb, bz); b0 = (ax, y1, az); b1 = (bx, y1, bz)
                tris.extend([[a0, a1, b1], [a0, b1, b0]])
                seeds.extend([0.0, 0.0]); phs.extend([y1 - yb, y1 - yb])
    soup.add_tris(np.array(tris, dtype=np.float64).reshape(-1, 3, 3), seeds, phs, 3)

    # 5. curbside-shops module boxes (src=5 obstacle-only): footprint w x 1.25m, height 8.8m
    tris, seeds, phs = [], [], []
    for x, z, nx, nz, w in curb_rows:
        hw = w * 0.5 + 0.35
        # right = up cross n in XZ: (nz, -nx)
        rx, rz = nz, -nx
        # module local x in [-hw, hw], local z in [-0.05, 1.25] along outward n
        pts = []
        for lx, lz in ((-hw, -0.05), (hw, -0.05), (hw, 1.25), (-hw, 1.25)):
            pts.append((x + rx * lx + nx * lz, z + rz * lx + nz * lz))
        yb, yt = hc.GROUND, hc.GROUND + 4.40
        for j in range(4):
            ax, az = pts[j]
            bx, bz = pts[(j + 1) % 4]
            a0 = (ax, yb, az); a1 = (bx, yb, bz); b0 = (ax, yt, az); b1 = (bx, yt, bz)
            tris.extend([[a0, a1, b1], [a0, b1, b0]])
            seeds.extend([0.0, 0.0]); phs.extend([4.4, 4.4])
    soup.add_tris(np.array(tris, dtype=np.float64).reshape(-1, 3, 3), seeds, phs, 5)
    print(f"[ray] shop obstacle boxes={len(curb_rows)} total tris={len(soup.V)}", flush=True)

    # 6. Bus stop shelters from curbside-props.csv kind==0 (6.8 x 1.9 canopy boxes, src=6 obstacle-only)
    tris, seeds, phs = [], [], []
    props_csv = os.path.join(route_dir, "curbside-props.csv")
    nbus = 0
    if os.path.exists(props_csv):
        for line in open(props_csv, encoding="utf-8"):
            if line.startswith("#"):
                continue
            r = line.strip().split(",")
            if len(r) < 8:
                continue
            try:
                kind = int(float(r[0]))
                x, z, nx, nz, a, b = float(r[2]), float(r[3]), float(r[4]), float(r[5]), float(r[6]), float(r[7])
            except ValueError:
                continue
            if kind != 0:
                continue
            nln = math.hypot(nx, nz) or 1.0
            nx, nz = nx / nln, nz / nln
            rx, rz = nz, -nx
            hw, hd = a * 0.5, b * 0.5
            pts = [(x + rx * lx + nx * lz, z + rz * lx + nz * lz) for lx, lz in ((-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd))]
            yb, yt = hc.GROUND, hc.GROUND + 3.75
            for j in range(4):
                ax, az = pts[j]
                bx, bz = pts[(j + 1) % 4]
                a0 = (ax, yb, az); a1 = (bx, yb, bz); b0 = (ax, yt, az); b1 = (bx, yt, bz)
                tris.extend([[a0, a1, b1], [a0, b1, b0]])
                seeds.extend([0.0, 0.0]); phs.extend([3.75, 3.75])
            nbus += 1
    soup.add_tris(np.array(tris, dtype=np.float64).reshape(-1, 3, 3), seeds, phs, 6)
    print(f"[ray] bus shelter obstacle boxes={nbus}", flush=True)

    soup.build_grid()
    return soup
