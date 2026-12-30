"""Run from repository root. Check the shader samples and the 2 m widening envelope."""

import csv, json
import numpy as np, struct, pathlib
from pathlib import Path
import shapely as g
from scipy.spatial import cKDTree
from scipy.ndimage import minimum_filter1d

R = pathlib.Path("release/godot/assets/models/hongkong/routes")


def parts():
    with (R / "kowloon.bin").open("rb") as f:

        def read(n):
            return struct.unpack("<" + "i" * n, f.read(n * 4))

        assert f.read(4) == b"KHK2"
        count, total = read(2)
        for i in range(count):
            rows = [struct.unpack("<iiff", f.read(16)) for j in range(read(1)[0])]
            nv, ni = read(2)
            v = np.fromfile(f, "<f4", nv * 3).reshape(-1, 3)
            t = np.fromfile(f, "<i4", ni).reshape(-1, 3)
            ends = np.cumsum([r[0] for r in rows])
            cuts = np.searchsorted(t[:, 0], ends)
            a = b = 0
            for (n, k, l, h), c, d in zip(rows, ends, cuts):
                yield i, k, l, h, v[a:c], t[b:d] - a
                a, b = c, d


v = np.loadtxt(R / "road-centres.csv", delimiter=",")
s, w, _ = np.loadtxt(R / "night-road.csv", delimiter=",").T
barriers = []
for i, k, l, h, p, t in parts():
    if l > 9:
        continue
    q = p[p[:, 1] < 10, ::2]
    if len(q):
        barriers.append(g.convex_hull(g.multipoints(q)))
with (R / "night-district.bin").open("rb") as f:
    f.read(8)
    for flag in (R / "street-visible.bin").read_bytes():
        h, _, _, _, n = struct.unpack("<ffBBH", f.read(12))
        q = np.fromfile(f, "<f4", n * 2).reshape(-1, 2)
        if flag:
            barriers.append(g.Polygon(q).buffer(0))
for row in (R / "harbour.csv").read_text().splitlines():
    name, y, x, z = row.split(",")
    file = R.parent / "workshop" / name / (name + ".gltf")
    doc = json.loads(file.read_bytes())
    m = doc["nodes"][0]["matrix"]
    pts = []
    for prim in doc["meshes"][0]["primitives"]:
        a = doc["accessors"][prim["attributes"]["POSITION"]]
        pts.extend(
            [
                [
                    a[b][0] + m[12] - 835000 + float(x),
                    -a[c][1] + m[14] + 819000 + float(z),
                ]
                for b in ("min", "max")
                for c in ("min", "max")
            ]
        )
    barriers.append(g.envelope(g.multipoints(pts)))
pts = g.points(v)
idx = g.STRtree(barriers)
d = g.distance(pts, idx.geometries[idx.nearest(pts)]) - w - 1.38
for file, cols, r in [
    ("footbridge-piers.csv", (0, 1), 2.1),
    ("frontage.csv", (2, 3), 2.35),
]:
    q = np.loadtxt(R / file, delimiter=",", usecols=cols)
    d = np.minimum(d, cKDTree(q).query(v)[0] - w - r)
for row in (R / "central-structures.csv").read_text(encoding="utf8").splitlines():
    a, b = map(float, row.split(",")[:2])
    d[(s >= a - 90) & (s <= b + 90)] = 0
ok = minimum_filter1d((d >= 0.52).astype(int), 11, mode="wrap")
ok[:15] = ok[-15:] = 0
edges = np.where(np.diff(ok))[0] + 1

runs = [(int(a) * 2, int(b) * 2) for a, b in edges.reshape(-1, 2) if b - a > 52]
code = (
    Path("engine/scripts/HongKongCircuit.cs")
    .read_text(encoding="utf8")
    .split("Vector2[] Widening = [")[1]
    .split("];")[0]
)
assert ", ".join("new(%d,%d)" % r for r in runs).replace(" ", "") == "".join(
    code.split()
).rstrip(",")
extra = np.zeros_like(s)
for a, b in runs:
    u = np.clip(np.minimum(s - a, b - s) / 38, 0, 1)
    extra += 0.5 * u * u * (3 - 2 * u)
assert np.max(extra) <= 0.5 and np.min(d[extra > 0] - extra[extra > 0]) > 0
print(
    "spans",
    len(runs),
    "length",
    sum(b - a for a, b in runs),
    "minimum margin",
    min((d - extra)[extra > 0]),
)
rows = list(csv.DictReader(open("tools/02_maps/hongkong/route/facade_samples.csv")))
groups = {}
for r in rows:
    key = (r["area"], int(r["station_m"]) // 1000)
    groups.setdefault(key, []).append(r)
lines = []
for (area, _), group in groups.items():
    rgb = np.array([list(bytes.fromhex(r["median_srgb"][1:])) for r in group])
    offset = np.array([float(r["offset_m"]) for r in group])
    w = 1 / (1 + (offset / 210) ** 2)
    color = np.average(rgb, axis=0, weights=w)
    tint = (
        np.clip((color / color.mean() - 1) * 2.5, -0.34, 0.34)
        * w.mean()
        * min(1, len(group) / 3)
    )
    x, z = [np.average([int(r[k]) for r in group], weights=w) for k in ["x_m", "z_m"]]
    lines.append(
        "                bias += vec3(%.3f,%.3f,%.3f) * (1.-smoothstep(60.,570.,distance(pos,vec2(%.1f,%.1f)))); // %s"
        % (*tint, x, z, area)
    )
shader = Path("engine/scripts/KowloonMesh.cs").read_text(encoding="utf8")
assert all(line in shader for line in lines)
print("samples", len(rows), "groups", len(lines))
