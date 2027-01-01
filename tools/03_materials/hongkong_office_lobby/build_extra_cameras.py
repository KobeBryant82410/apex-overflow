"""Generate ray-verified up-shot (window+lobby) and driving-view camera CSVs from live office-lobbies.csv."""
import csv
import math
import os

import numpy as np

import hk_common as hc
import ray_walls as rw

WORK_DIR = os.path.join(hc.ROOT, "logs", "hk-lobby-work")


def main():
    circ = hc.Circuit()
    curb_rows = []
    for line in open(os.path.join(hc.ROUTE_DIR, "curbside-shops.csv"), encoding="utf-8"):
        r = line.strip().split(",")
        if len(r) >= 7:
            try:
                curb_rows.append((float(r[2]), float(r[3]), float(r[4]), float(r[5]), float(r[6])))
            except ValueError:
                pass
    soup = rw.build_full_soup(circ, hc.ROUTE_DIR, hc.REF_DIR, curb_rows)

    rows = []
    with open(os.path.join(hc.ROUTE_DIR, "office-lobbies.csv"), encoding="utf-8") as f:
        for line in f:
            if line.startswith("#") or not line.strip():
                continue
            parts = line.strip().split(",")
            if parts[0] == "id":
                continue
            rows.append(dict(id=int(parts[0]), src=parts[1], cx=float(parts[3]), cz=float(parts[4]),
                             nx=float(parts[5]), nz=float(parts[6]), w=float(parts[7]), cl=float(parts[8]),
                             s=float(parts[15]), d=float(parts[16])))

    # Prefer lobbies that rendered cleanly in close-ups: 1,3,4,6,7,8,9,10,13,15,18,20,21 etc. -- take all with good geometry, rank
    up_lines = []
    n = len(circ.centres)
    for r in rows:
        got = 0
        for dist in (62.0, 70.0, 78.0, 58.0, 86.0):
            for ang in (0.0, 10.0, -10.0, 18.0, -18.0):
                if got >= 2:
                    break
                ar = math.radians(ang)
                dx = r["nx"] * math.cos(ar) + r["nx"] * 0  # outward normal rotated by tangent component
                ux, uz = -r["nz"], r["nx"]
                dx = r["nx"] * math.cos(ar) + ux * math.sin(ar)
                dz = r["nz"] * math.cos(ar) + uz * math.sin(ar)
                ex, ez = r["cx"] + dx * dist, r["cz"] + dz * dist
                ey = 10.0
                if not soup.eye_clearance(ex, ey, ez, 8.0):
                    continue
                # clear rays to lobby center (y=7.5, z_local=2.0) and upper facade windows (y=22,30,38 at z_local=0.45)
                targets = [(r["cx"] + r["nx"] * 2.0, 7.4, r["cz"] + r["nz"] * 2.0)]
                for y in (22.0, 30.0, 38.0):
                    targets.append((r["cx"] + r["nx"] * 0.45, y, r["cz"] + r["nz"] * 0.45))
                ok = all(soup.ray_clear((ex, ey, ez), t, max_frac=0.975) for t in targets)
                if not ok:
                    continue
                # target y in [25, 30] per prompt spec, FOV 64 so ground lobby (y 5-12) stays in lower frame
                tgx, tgz = r["cx"] + r["nx"] * 1.0, r["cz"] + r["nz"] * 1.0
                label = f"UP_L{r['id']:02d}_{r['src']}_d{int(dist)}_a{int(ang)}"
                up_lines.append(f"{label},{ex:.2f},10.0,{ez:.2f},{tgx:.2f},26.5,{tgz:.2f},64")
                got += 1
            if got >= 2:
                break
    with open(os.path.join(WORK_DIR, "up_final_cand.csv"), "w") as f:
        f.write("\n".join(up_lines[:28]) + "\n")

    # Driving view cameras: eye exactly on route centerline at station s with y = DeckHeight(s) + 2.6,
    # looking toward lobby entrance (blend slightly toward road ahead so still reads as driver view).
    drv_lines = []
    # precompute station s array along centres
    for idx, r in enumerate(rows):
        # route point at lobby projection s and approach stations before it
        got = 0
        for back in (30.0, 45.0, 15.0, 60.0, 75.0):
            for lat_off in (0.0, 2.5, -2.5, 4.5, -4.5):
                if got >= 3:
                    break
                st = (r["s"] - back) % hc.LENGTH
                ry = float(circ.deck_height(st)[0])
                if ry < 4.5 or ry > 5.6 or circ.near_structure(st, pad=10.0)[0] or circ.tunnel_or_approach(st)[0]:
                    continue
                i0 = int(st / hc.LENGTH * n) % n
                frac = (st / hc.LENGTH * n) - i0
                p0 = circ.centres[i0]
                p1 = circ.centres[(i0 + 1) % n]
                qx, qz = p0[0] * (1 - frac) + p1[0] * frac, p0[1] * (1 - frac) + p1[1] * frac
                # offset slightly laterally (simulate lane offset within HalfWidth-1.5)
                tx, tz = (p1[0] - p0[0]), (p1[1] - p0[1])
                tl = math.hypot(tx, tz) or 1.0
                rxv, rzv = tz / tl, -tx / tl
                ex, ez = qx + rxv * lat_off, qz + rzv * lat_off
                eye_y = ry + 2.6
                tx_l = r["cx"] + r["nx"] * 1.6
                tz_l = r["cz"] + r["nz"] * 1.6
                # must have clear 3D line of sight from driver eye to lobby and canopy sign
                if not soup.ray_clear((ex, eye_y, ez), (tx_l, 7.5, tz_l), max_frac=0.96):
                    continue
                if not soup.ray_clear((ex, eye_y, ez), (tx_l, 10.3, tz_l), max_frac=0.96):
                    continue
                # blend target 85% lobby + 15% road ahead so driving perspective natural
                tgx = tx_l * 0.85 + qx * 0.15
                tgz = tz_l * 0.85 + qz * 0.15
                label = f"DRV_L{r['id']:02d}_s{int(st)}_b{int(back)}"
                drv_lines.append(f"{label},{ex:.2f},{eye_y:.2f},{ez:.2f},{tgx:.2f},8.4,{tgz:.2f},60")
                got += 1
            if got >= 3:
                break
    with open(os.path.join(WORK_DIR, "drive_final_cand.csv"), "w") as f:
        f.write("\n".join(drv_lines[:60]) + "\n")
    print(f"up candidates={min(len(up_lines), 28)} drive candidates={min(len(drv_lines), 60)}")


if __name__ == "__main__":
    main()
