"""Offline placement generator for HK Grade-A office ground-floor high-poly lobbies.

Exact 3D ray-verified placement against the live scene wall triangle soup:
  - kowloon.bin (KHK2) upright wall triangles with exact part seed & height
  - night-district.bin visible HKD1 ring walls (BuildTowers geometry, buildingKey.X seed)
  - interiors.bin walls, landmark runtime AABBs, and curbside-shops.csv ground module boxes as obstacles

Every emitted lobby is verified by ~100 3D rays that the first wall hit behind/around its envelope
is the host office wall itself (matching seed + IsOfficeGroup + shader office formula), flat/vertical
within z in [-0.35,+0.30] m of anchor (so backdrop at z=0.50 sits in front of host wall and glass at z=2.20
has 1.70 m closed interior depth), and free of intruding neighbor walls, shop modules or landmarks.

Re-run before final screenshots to read latest kowloon.bin / KowloonMesh.cs / curbside-shops.csv.
"""
import json
import math
import os
import time

import numpy as np
import shapely
from scipy.spatial import cKDTree
from shapely.geometry import Point, Polygon

import hk_common as hc
import ray_walls as rw

WORK_DIR = os.path.join(hc.ROOT, "logs", "hk-lobby-work")
OUT_CSV = os.path.join(hc.ROUTE_DIR, "office-lobbies.csv")

NAMES = [
    "HARBOUR FINANCE TOWER", "CENTRAL COMMERCIAL CENTRE", "VICTORIA BAY CENTRE",
    "QUEENS ROAD PLAZA", "PACIFIC GATE TOWER", "EXCHANGE CHAMBERS",
    "ADMIRALTY CENTRE", "WAN CHAI TRADE TOWER", "NATHAN COMMERCIAL HOUSE",
    "CANTON ROAD CENTRE", "HARBOURSIDE PLAZA", "GRAND CENTRAL TOWER",
    "METROPOLIS OFFICE TOWER", "ORIENTAL TRADE CENTRE", "COSMOPOLITAN HOUSE",
    "STATUE SQUARE TOWER", "GLOUCESTER ROAD CENTRE", "DES VOEUX CENTRE",
    "SILVERCORD OFFICE TOWER", "PEAK VIEW CENTRE", "STAR FERRY HOUSE",
]


def shader_office(seed, x, z, h):
    family = math.fmod(seed * 41.39, 1.0)
    if family < 0:
        family += 1.0
    central = (2480.0 < z < 3630.0) and (-1250.0 < x < 160.0)
    waterfront = ((2550.0 < z < 3200.0) or (1300.0 < z < 1900.0) or (x < 0.0 and 400.0 < z < 1200.0))
    curtain = (family > (0.80 if central else 0.90)) and (central or waterfront) and (h > 45.0)
    return curtain or (family > (0.56 if central else 0.73)) or (seed > 0.92)


def main():
    t0 = time.time()
    os.makedirs(WORK_DIR, exist_ok=True)
    is_office, bk_x, c_body, key_expr = hc.load_office_formula()
    circ = hc.Circuit()

    # Load curbside-shops rows (A ground modules rendered by HongKongGroundFloor)
    curb_rows = []
    curb_csv = os.path.join(hc.ROUTE_DIR, "curbside-shops.csv")
    if os.path.exists(curb_csv):
        for line in open(curb_csv, encoding="utf-8"):
            if line.startswith("#"):
                continue
            r = line.strip().split(",")
            if len(r) >= 7:
                try:
                    curb_rows.append((float(r[2]), float(r[3]), float(r[4]), float(r[5]), float(r[6])))
                except ValueError:
                    pass
    print(f"[lobby-gen] curbside module rows={len(curb_rows)}", flush=True)

    soup = rw.build_full_soup(circ, hc.ROUTE_DIR, hc.REF_DIR, curb_rows)
    print(f"[lobby-gen] 3D wall soup ready: {len(soup.V)} tris in {time.time() - t0:.1f}s", flush=True)

    # Candidate building ground footprints for edge enumeration
    khk2 = hc.load_kowloon_seed_buildings(circ=circ, max_route_dist=140.0)
    hkd1_raw = hc.load_hkd1_buildings()  # visible only, h>=40
    for x in hkd1_raw:
        x["seed"] = bk_x(*x["ring0"])

    # Tree & pier proximity for bollard/planter masks
    tree_pts = []
    for fn in ("local-trees.csv", "trees.csv"):
        fp = os.path.join(hc.ROUTE_DIR, fn)
        if os.path.exists(fp):
            for line in open(fp, encoding="utf-8"):
                r = line.strip().split(",")
                if len(r) >= 2:
                    tree_pts.append((float(r[0]), float(r[1])))
    fp = os.path.join(hc.ROUTE_DIR, "pavement-infill.csv")
    if os.path.exists(fp):
        for line in open(fp, encoding="utf-8"):
            r = line.strip().split(",")
            if len(r) >= 5 and float(r[4]) >= 0.5:
                tree_pts.append((float(r[0]), float(r[1])))
    tree_kd = cKDTree(np.array(tree_pts)) if tree_pts else None

    pier_pts = []
    fp = os.path.join(hc.ROUTE_DIR, "footbridge-piers.csv")
    if os.path.exists(fp):
        for line in open(fp, encoding="utf-8"):
            r = line.strip().split(",")
            if len(r) >= 2:
                pier_pts.append((float(r[0]), float(r[1])))
    pier_kd = cKDTree(np.array(pier_pts)) if pier_pts else None

    def P(cx, cz, ux, uz, nx, nz, x, y, z):
        return (cx + ux * x + nx * z, y, cz + uz * x + nz * z)

    rej_stats = {"miss": 0, "z_out": 0, "src": 0, "seed": 0, "office": 0, "spread": 0, "env": 0}

    def wall_rays_ok(cx, cz, ux, uz, nx, nz, w, cl, seed, src_code):
        src_expect = 1 if src_code == "khk2" else 2
        hw = w * 0.5
        # 1. Actual lobby body footprint (incl. ground plinth halfW+0.32): rays from canopy front down to z=0.33
        for y in (5.5, 8.9):
            for xoff in np.linspace(-hw - 0.30, hw + 0.30, 15):
                p0 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, cl + 0.45)
                p1 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, 0.33)
                if len(soup.segment_hits(p0, p1)[0]):
                    rej_stats["env"] += 1
                    return None
        # Inner glass line to backdrop interior pocket must be clear of all obstacles
        for y in (5.4, 7.4, 8.9):
            for xoff in np.linspace(-hw + 0.1, hw - 0.1, 13):
                p0 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, 2.18)
                p1 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, 0.33)
                if len(soup.segment_hits(p0, p1)[0]):
                    rej_stats["env"] += 1
                    return None
        # Canopy outer side strips (x out to halfW+0.85) checked above shop module height (y=10.1 > shop top 9.18)
        for xoff in (-hw - 0.8, -hw - 0.55, hw + 0.55, hw + 0.8):
            p0 = P(cx, cz, ux, uz, nx, nz, xoff, 10.1, cl + 0.45)
            p1 = P(cx, cz, ux, uz, nx, nz, xoff, 10.1, 0.33)
            if len(soup.segment_hits(p0, p1)[0]):
                rej_stats["env"] += 1
                return None

        # 2. Host wall plane rays strictly inside lobby span: hit wall's OWN triangle seed must be office
        z_hits, seeds_hit = [], []
        xs = np.linspace(-hw + 0.18, hw - 0.18, 13)
        for y in (5.35, 6.45, 7.6, 8.85):
            for xoff in xs:
                p0 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, 0.32)
                p1 = P(cx, cz, ux, uz, nx, nz, float(xoff), y, -1.8)
                t, idx = soup.segment_hits(p0, p1)
                if len(t) == 0:
                    rej_stats["miss"] += 1
                    return None
                hp = (p0[0] + (p1[0] - p0[0]) * t[0], p0[1] + (p1[1] - p0[1]) * t[0], p0[2] + (p1[2] - p0[2]) * t[0])
                zh = (hp[0] - cx) * nx + (hp[2] - cz) * nz
                if zh < -0.30 or zh > 0.30:
                    rej_stats["z_out"] += 1
                    return None
                ti = int(idx[0])
                if int(soup.src[ti]) != src_expect:
                    rej_stats["src"] += 1
                    return None
                ws = float(soup.seeds[ti])
                ph = float(soup.ph[ti])
                if not (is_office(ws, hp[0], hp[2]) and shader_office(ws, hp[0], hp[2], ph)):
                    rej_stats["office"] += 1
                    return None
                # For HKD1 all visible walls of this building ring share buildingKey seed
                if src_code == "hkd1" and abs(ws - seed) > 1e-5:
                    rej_stats["seed"] += 1
                    return None
                z_hits.append(zh)
                seeds_hit.append(ws)
        spread = max(z_hits) - min(z_hits)
        if spread > 0.14:
            rej_stats["spread"] += 1
            return None
        vals, counts = np.unique(np.round(seeds_hit, 6), return_counts=True)
        wall_seed = float(vals[int(np.argmax(counts))])

        # Parapet / tie-rod backing at y=11.65 (optional; wall seed office verified)
        pmode = 1
        for xoff in (-w * 0.28, 0.0, w * 0.28):
            p0 = P(cx, cz, ux, uz, nx, nz, xoff, 11.65, cl)
            p1 = P(cx, cz, ux, uz, nx, nz, xoff, 11.65, -1.2)
            t, idx = soup.segment_hits(p0, p1)
            if len(t) == 0:
                pmode = 0
                break
            hp = (p0[0] + (p1[0] - p0[0]) * t[0], p0[1] + (p1[1] - p0[1]) * t[0], p0[2] + (p1[2] - p0[2]) * t[0])
            zh = (hp[0] - cx) * nx + (hp[2] - cz) * nz
            ti = int(idx[0])
            tseed = float(soup.seeds[ti])
            if zh < -0.32 or zh > 0.26 or int(soup.src[ti]) != src_expect or not is_office(tseed, hp[0], hp[2]):
                pmode = 0
                break
        return (spread, pmode, wall_seed)

    raw_cands = []
    edge_seen = 0
    for b in khk2 + hkd1_raw:
        if b["height"] < 40.0:
            continue
        poly = b["poly"].buffer(0)
        if poly.geom_type != "Polygon" or poly.area < 120.0 or poly.length < 36.0:
            continue
        seed = float(b["seed"])
        src_code = b["src"]
        shapely.prepare(poly)
        coords = list(poly.exterior.coords)[:-1]
        for i in range(len(coords)):
            ax, az = coords[i]
            bx, bz = coords[(i + 1) % len(coords)]
            ex, ez = bx - ax, bz - az
            L = math.hypot(ex, ez)
            if L < 10.8:
                continue
            ux, uz = ex / L, ez / L
            # outward normal: test both candidates with exact wall containment
            mx, mz = (ax + bx) * 0.5, (az + bz) * 0.5
            nx, nz = -uz, ux
            okn = (shapely.contains_xy(poly, mx - nx * 0.5, mz - nz * 0.5)
                   and not shapely.contains_xy(poly, mx + nx * 0.4, mz + nz * 0.4))
            if not okn:
                nx, nz = uz, -ux
                okn = (shapely.contains_xy(poly, mx - nx * 0.5, mz - nz * 0.5)
                       and not shapely.contains_xy(poly, mx + nx * 0.4, mz + nz * 0.4))
            if not okn or not is_office(seed, mx, mz):
                continue
            edge_seen += 1
            found_on_edge = 0
            for w_t in (18.0, 16.0, 14.0, 12.0, 10.0):
                w = float(min(w_t, math.floor((L - 0.6) * 2) / 2.0))
                if w < 10.0:
                    continue
                n_slots = max(1, int(math.ceil((L - w) / 3.5)) + 1)
                for sidx in range(n_slots + 1):
                    off = 0.3 + (L - w - 0.6) * sidx / max(n_slots, 1)
                    cx, cz = ax + ux * (off + w * 0.5), az + uz * (off + w * 0.5)
                    q, s, dist, lat, ry = circ.project(np.array([[cx, cz]]))
                    d = float(dist[0]); st = float(s[0]); ry0 = float(ry[0])
                    if d < 25.0 or d > 120.0:
                        continue
                    if ry0 < 4.35 or ry0 > 5.65:
                        continue
                    if circ.near_structure(st, pad=22.0)[0] or circ.tunnel_or_approach(st)[0]:
                        continue
                    toq = q[0] - np.array([cx, cz])
                    facing = float((nx * toq[0] + nz * toq[1]) / math.hypot(toq[0], toq[1]))
                    if facing < 0.32:
                        continue
                    if not (is_office(seed, cx, cz) and shader_office(seed, cx, cz, b["height"])):
                        continue
                    for cl in (6.2, 5.6, 5.0, 4.7):
                        # canopy outer corners & forecourt clear of carriageway (margins exceed C# runtime check)
                        hw_c = w * 0.5 + 0.85
                        cts = np.linspace(-hw_c, hw_c, 11)
                        cpts = np.array([[cx + ux * t + nx * cl, cz + uz * t + nz * cl] for t in cts]
                                        + [[cx - ux * hw_c + nx * 0.4, cz - uz * hw_c + nz * 0.4],
                                           [cx + ux * hw_c + nx * 0.4, cz + uz * hw_c + nz * 0.4]])
                        if not circ.clear_carriageway(cpts, 2.0).all():
                            continue
                        wr = wall_rays_ok(cx, cz, ux, uz, nx, nz, w, cl, seed, src_code)
                        if wr is None:
                            continue
                        spread, pmode, zmean = wr
                        # quality score
                        spread, pmode, wall_seed = wr[0], wr[1], wr[2]
                        score = w * 0.38 + facing * 14.0 - abs(d - 46.0) * 0.06 - spread * 10.0 - (cl * 0.1)
                        raw_cands.append(dict(
                            src=src_code, seed=wall_seed, slice_seed=seed, cx=cx, cz=cz, ux=ux, uz=uz, nx=nx, nz=nz,
                            w=w, cl=cl, bld_h=b["height"], s=st, d=d, facing=facing, score=score,
                            pmode=pmode, zmean=zmean, key_seed=seed,
                        ))
                        found_on_edge += 1
                        break  # best canopy length for this (w, slot)
                    if found_on_edge >= 2:
                        break
                if found_on_edge >= 3:
                    break

    print(f"[lobby-gen] ray-verified raw candidates={len(raw_cands)} from edges={edge_seen} rej={rej_stats} ({time.time() - t0:.1f}s)", flush=True)

    raw_cands.sort(key=lambda c: -c["score"])
    bus_pts = []
    props_csv = os.path.join(hc.ROUTE_DIR, "curbside-props.csv")
    if os.path.exists(props_csv):
        for line in open(props_csv, encoding="utf-8"):
            if line.startswith("#"):
                continue
            r = line.strip().split(",")
            if len(r) >= 6:
                try:
                    if int(float(r[0])) == 0:
                        bus_pts.append((float(r[2]), float(r[3])))
                except ValueError:
                    pass
    print(f"[lobby-gen] bus shelter centers={len(bus_pts)}", flush=True)

    selected = []
    for c in raw_cands:
        # No lobby directly behind a bus shelter canopy
        bus_block = False
        for bx, bz in bus_pts:
            dx, dz = bx - c["cx"], bz - c["cz"]
            sx, fz = dx * c["ux"] + dz * c["uz"], dx * c["nx"] + dz * c["nz"]
            if abs(sx) < c["w"] * 0.5 + 4.2 and -0.5 < fz < 10.0:
                bus_block = True
                break
        if bus_block:
            continue
        # 1 lobby per physical building footprint: group key by proximity & normal alignment or exact oid not tracked; use min distance 26m + same seed overlap check
        if any(math.hypot(c["cx"] - o["cx"], c["cz"] - o["cz"]) < 25.0 for o in selected):
            continue
        # Avoid two lobbies on same continuous wall face: if centers within 46m and normals parallel & anchors coplanar
        dup_face = False
        for o in selected:
            if abs(c["nx"] * o["nx"] + c["nz"] * o["nz"]) > 0.985 and math.hypot(c["cx"] - o["cx"], c["cz"] - o["cz"]) < 48.0:
                # perpendicular faces on same building are fine if their boxes don't touch
                pass
            dx, dz = c["cx"] - o["cx"], c["cz"] - o["cz"]
            # project into o frame
            side_o = dx * o["ux"] + dz * o["uz"]
            fwd_o = dx * o["nx"] + dz * o["nz"]
            if abs(fwd_o) < 7.5 and abs(side_o) < (c["w"] + o["w"]) * 0.5 + 4.0:
                dup_face = True
                break
        if dup_face:
            continue

        # Bollard / planter / column masks (per exact slot)
        bmask = 0
        for bi in range(15):
            xoff = (bi - 7) * 1.8
            if abs(xoff) > c["w"] * 0.5 + 0.4 or abs(xoff) < 2.7:
                continue
            px = c["cx"] + c["ux"] * xoff + c["nx"] * 3.65
            pz = c["cz"] + c["uz"] * xoff + c["nz"] * 3.65
            if not circ.clear_carriageway(np.array([[px, pz]]), 1.8)[0]:
                continue
            if tree_kd is not None and len(tree_kd.query_ball_point([px, pz], 1.15)) > 0:
                continue
            if pier_kd is not None and len(pier_kd.query_ball_point([px, pz], 1.6)) > 0:
                continue
            # soup ray horizontal 2.5m cross check so no shop box overlaps bollard
            okb = True
            for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                if len(soup.segment_hits((px, 5.4, pz), (px + dx * 1.2, 5.4, pz + dz * 1.2))[0]):
                    okb = False
                    break
            if okb:
                bmask |= (1 << bi)

        pmask = 0
        for pi, sgn in enumerate((-1, 1)):
            px = c["cx"] + c["ux"] * (sgn * (c["w"] * 0.5 + 0.35)) + c["nx"] * 3.30
            pz = c["cz"] + c["uz"] * (sgn * (c["w"] * 0.5 + 0.35)) + c["nz"] * 3.30
            if not circ.clear_carriageway(np.array([[px, pz]]), 1.6)[0]:
                continue
            if tree_kd is not None and len(tree_kd.query_ball_point([px, pz], 1.5)) > 0:
                continue
            okp = True
            for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                if len(soup.segment_hits((px, 5.4, pz), (px + dx * 1.6, 5.4, pz + dz * 1.6))[0]):
                    okp = False
                    break
            if okp:
                pmask |= (1 << pi)

        col_ok = True
        for sgn in (-1, 1):
            px = c["cx"] + c["ux"] * (sgn * (c["w"] * 0.5 - 0.55)) + c["nx"] * (c["cl"] - 0.55)
            pz = c["cz"] + c["uz"] * (sgn * (c["w"] * 0.5 - 0.55)) + c["nz"] * (c["cl"] - 0.55)
            if not circ.clear_carriageway(np.array([[px, pz]]), 1.8)[0]:
                col_ok = False
            if len(soup.segment_hits((px, 4.9, pz), (px, 9.4, pz))[0]) > 0:
                col_ok = False
            if len(soup.segment_hits((px - 0.8, 6.5, pz), (px + 0.8, 6.5, pz))[0]) > 0:
                col_ok = False

        # deterministic variant from position & seed
        variant = int(abs(int(c["seed"] * 65521)) + int(c["cx"] * 7)) % 3
        street_no = 1 + int((c["seed"] * 9973.0 + abs(c["cx"])) % 88)
        name = NAMES[int(abs(c["seed"] * 100003.0 + c["cz"])) % len(NAMES)]
        c.update(bmask=bmask, pmask=pmask, col_ok=col_ok, variant=variant, street_no=street_no, name=name)
        selected.append(c)
        if len(selected) >= 90:
            break

    selected.sort(key=lambda c: c["s"])
    for i, c in enumerate(selected):
        c["id"] = i + 1
    print(f"[lobby-gen] selected={len(selected)} (khk2={sum(1 for c in selected if c['src']=='khk2')}, "
          f"hkd1={sum(1 for c in selected if c['src']=='hkd1')}) ({time.time() - t0:.1f}s)", flush=True)

    cols = ["id", "src", "seed", "cx", "cz", "nx", "nz", "width", "canopy_len", "bld_h",
            "variant", "street_no", "bmask", "pmask", "col_ok", "route_s", "route_dist", "facing",
            "seg_ax", "seg_az", "seg_bx", "seg_bz", "name", "parapet_mode"]
    header_lines = [
        "# Office Grade-A ground-floor high-poly lobby placements (tools/03_materials/hongkong_office_lobby/generate_office_lobbies.py)",
        "# All rows verified by 3D rays against live kowloon.bin / night-district.bin walls + IsOfficeGroup + shader office + ClearOfCarriageway.",
        "# bmask: bit i (0..14) -> stainless bollard at local x=(i-7)*1.8m, z=3.65m; pmask: bit0/1 -> granite planter at x=+-(w/2+0.35), z=3.30m.",
        "# parapet_mode: 1 = stone rear parapet + steel tie rods (wall-backed at y=11.65m), 0 = pure cantilevered portico canopy with outer columns.",
        "# Last 4 coords before name: seg_ax,seg_az,seg_bx,seg_bz = occupied wall segment endpoints (for shop dedupe).",
    ]
    with open(OUT_CSV, "w", encoding="utf-8", newline="") as f:
        for hl in header_lines:
            f.write(hl + "\n")
        f.write(",".join(cols) + "\n")
        for c in selected:
            hw = c["w"] * 0.5
            sax, saz = c["cx"] - c["ux"] * hw, c["cz"] - c["uz"] * hw
            sbx, sbz = c["cx"] + c["ux"] * hw, c["cz"] + c["uz"] * hw
            vals = [c["id"], c["src"], f"{c['seed']:.6f}", f"{c['cx']:.3f}", f"{c['cz']:.3f}",
                    f"{c['nx']:.5f}", f"{c['nz']:.5f}", f"{c['w']:.2f}", f"{c['cl']:.2f}", f"{c['bld_h']:.1f}",
                    c["variant"], c["street_no"], c["bmask"], c["pmask"], int(c["col_ok"]),
                    f"{c['s']:.2f}", f"{c['d']:.2f}", f"{c['facing']:.4f}",
                    f"{sax:.3f}", f"{saz:.3f}", f"{sbx:.3f}", f"{sbz:.3f}", c["name"], c["pmode"]]
            f.write(",".join(str(v) for v in vals) + "\n")

    with open(os.path.join(WORK_DIR, "lobby_occupied_segments.csv"), "w", encoding="utf-8") as f:
        f.write("# ax,az,bx,bz,nx,nz,width,id\n")
        for c in selected:
            hw = c["w"] * 0.5
            f.write(f"{c['cx'] - c['ux'] * hw:.3f},{c['cz'] - c['uz'] * hw:.3f},"
                    f"{c['cx'] + c['ux'] * hw:.3f},{c['cz'] + c['uz'] * hw:.3f},"
                    f"{c['nx']:.5f},{c['nz']:.5f},{c['w']:.2f},{c['id']}\n")

    # Camera candidates with true 3D ray clearance against soup (walls, landmarks, interiors, shop modules)
    def eye_free(ex, ey, ez):
        # eye must not be inside any closed obstacle: shoot 4 rays in XZ and ensure not hitting a wall from inside shop/landmark box
        # stronger: eye_clearance + ray_clear to 4 far points at same height (if inside a closed box, rays exit through box walls)
        if not soup.eye_clearance(ex, ey, ez, 2.6):
            return False
        return True

    close_cams = []
    for c in selected:
        got = 0
        for dc in (22.0, 26.0, 30.0, 34.0, 19.0):
            for lo in (0.0, 4.0, -4.0, 8.0, -8.0, 12.0, -12.0):
                if got >= 3:
                    break
                ex = c["cx"] + c["nx"] * dc + c["ux"] * lo
                ez = c["cz"] + c["nz"] * dc + c["uz"] * lo
                ey = 7.0
                if not eye_free(ex, ey, ez):
                    continue
                ok = True
                # verify clear sightlines to entrance center, two side door bays and canopy sign box
                targets = [(0.0, 6.4, 2.3), (-c["w"] * 0.28, 6.6, 2.3), (c["w"] * 0.28, 6.6, 2.3), (0.0, 10.3, c["cl"])]
                for xoff, y, zl in targets:
                    tx, _, tz = P(c["cx"], c["cz"], c["ux"], c["uz"], c["nx"], c["nz"], xoff, y, zl)
                    if not soup.ray_clear((ex, ey, ez), (tx, y, tz), max_frac=0.95):
                        ok = False
                        break
                if not ok:
                    continue
                tag = f"L{c['id']:02d}_{c['src']}_{int(c['w'])}m_d{int(dc)}"
                if lo != 0.0:
                    tag += f"_x{int(lo)}"
                tgt_x, _, tgt_z = P(c["cx"], c["cz"], c["ux"], c["uz"], c["nx"], c["nz"], lo * 0.2, 7.5, 1.6)
                close_cams.append(dict(label=tag, eye=(ex, ey, ez), tgt=(tgt_x, 7.7, tgt_z), lid=c["id"], s=c["s"]))
                got += 1
        if len(close_cams) >= 80:
            break

    up_cams = []
    for c in selected:
        got = 0
        for dist_u in (56.0, 64.0, 72.0, 48.0, 80.0):
            for ang_off in (0.0, 12.0, -12.0, 22.0, -22.0):
                if got >= 3:
                    break
                ar = math.radians(ang_off)
                dx = c["nx"] * math.cos(ar) + c["ux"] * math.sin(ar)
                dz = c["nz"] * math.cos(ar) + c["uz"] * math.sin(ar)
                ex, ez = c["cx"] + dx * dist_u, c["cz"] + dz * dist_u
                ey = 9.5
                if not eye_free(ex, ey, ez) or not soup.eye_clearance(ex, ey, ez, 6.0):
                    continue
                ok = True
                # ground lobby center + upper window points (y = 18, 26, 34) clear
                targets = [(0.0, 7.2, 2.1), (-c["w"] * 0.22, 19.0, 0.45), (0.0, 27.0, 0.45), (c["w"] * 0.22, 34.0, 0.45)]
                for xoff, y, zl in targets:
                    tx, _, tz = P(c["cx"], c["cz"], c["ux"], c["uz"], c["nx"], c["nz"], xoff, y, zl)
                    if not soup.ray_clear((ex, ey, ez), (tx, y, tz), max_frac=0.97):
                        ok = False
                        break
                if not ok:
                    continue
                label = f"UP_L{c['id']:02d}_d{int(dist_u)}_a{int(ang_off)}"
                # aim so ground lobby occupies lower ~1/4 of frame and windows y=12..50 fill upper 3/4
                tgt_y = 15.8 + (dist_u - 56.0) * 0.05
                up_cams.append(dict(label=label, eye=(ex, ey, ez), tgt=(c["cx"] + c["nx"] * 1.2, tgt_y, c["cz"] + c["nz"] * 1.2), lid=c["id"]))
                got += 1
        if len(up_cams) >= 36:
            break

    with open(os.path.join(WORK_DIR, "cam_day_close_cand.csv"), "w") as f:
        for cm in close_cams:
            e, t = cm["eye"], cm["tgt"]
            f.write(f"{cm['label']},{e[0]:.2f},{e[1]:.2f},{e[2]:.2f},{t[0]:.2f},{t[1]:.2f},{t[2]:.2f},56\n")
    with open(os.path.join(WORK_DIR, "cam_up_cand.csv"), "w") as f:
        for cm in up_cams:
            e, t = cm["eye"], cm["tgt"]
            f.write(f"{cm['label']},{e[0]:.2f},{e[1]:.2f},{e[2]:.2f},{t[0]:.2f},{t[1]:.2f},{t[2]:.2f},58\n")

    # Driving chase stations: ~38m before each selected lobby (and verified non-tunnel / normal deck height)
    drv_st = []
    for c in selected:
        for back in (38.0, 52.0):
            st = (c["s"] - back) % hc.LENGTH
            ry = float(circ.deck_height(st)[0])
            if 4.5 < ry < 5.5 and not circ.tunnel_or_approach(st)[0]:
                drv_st.append(round(st, 1))
                break
    with open(os.path.join(WORK_DIR, "drive_stations.txt"), "w") as f:
        f.write(",".join(str(x) for x in sorted(set(drv_st))[:48]))

    summary = dict(
        total=len(selected),
        khk2=sum(1 for c in selected if c["src"] == "khk2"),
        hkd1=sum(1 for c in selected if c["src"] == "hkd1"),
        within_120m=sum(1 for c in selected if 25.0 <= c["d"] <= 120.0),
        dist_min=min((c["d"] for c in selected), default=0),
        dist_max=max((c["d"] for c in selected), default=0),
        width_min=min((c["w"] for c in selected), default=0),
        width_max=max((c["w"] for c in selected), default=0),
        close_cand=len(close_cams), up_cand=len(up_cams), drive_stations=len(drv_st),
        stations=[round(c["s"], 1) for c in selected],
    )
    with open(os.path.join(WORK_DIR, "lobby_summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, ensure_ascii=False, indent=2)
    print(json.dumps({k: v for k, v in summary.items() if k != "stations"}, indent=2), flush=True)
    print(f"[lobby-gen] done in {time.time() - t0:.1f}s", flush=True)


if __name__ == "__main__":
    main()
