"""Bake Zürich from a local data extract in .tmp-z (see docs/TECHNICAL_ARCHITECTURE.md)."""
import struct, shutil
from build_geneva import polygons, read_circuit
from build_geneva_grass import candidates
import json, numpy as np, pathlib

P = pathlib.Path(".tmp-z")
s = (P / "zurich-geodata.js").read_text(encoding="utf8")
d = json.JSONDecoder().raw_decode(s[s.index("{") :])[0]
r = d["roads"]
b = d["buildings"]
tiles = json.loads((P / "index.json").read_text())["tiles"]
import networkx as nx, shapely
from scipy.spatial import cKDTree
from build_geneva_routes import smooth, radius

G = nx.Graph()
for a in r:
    if (
        a["tunnel"]
        or a["width"] < 5
        or a["kind"] in ("footway", "steps", "cycleway", "path")
    ):
        continue
    v = list(map(tuple, np.array(a["pts"]).reshape(-1, 2)))
    for i, j in zip(v, v[1:]):
        if i != j:
            G.add_edge(
                i,
                j,
                weight=np.linalg.norm(np.subtract(i, j))
                * (1 + max(0, 9 - a["width"]) * 0.06),
                name=a["name"],
            )
G = G.subgraph(max(nx.biconnected_components(G), key=len))
nodes = list(G)
k = cKDTree(nodes)


def route(anchors):
    stops = [nodes[i] for i in k.query(anchors)[1]]
    path = []
    seen = set()
    for a, c in zip(stops, stops[1:] + stops[:1]):
        for pt in nx.shortest_path(G, a, c, weight="weight")[:-1]:
            if pt in seen:
                while path[-1] != pt:
                    seen.remove(path.pop())
            else:
                path.append(pt)
                seen.add(pt)
    pts = smooth(np.array(path))
    line = shapely.LinearRing(pts)
    print(
        round(line.length),
        line.is_simple,
        radius(pts).min(),
        shapely.is_valid_reason(line),
    )
    return pts


A = [
    [350, 890],
    [150, 930],
    [-300, 1270],
    [-760, 1370],
    [-790, 1810],
    [-1060, 1660],
    [-1200, 1100],
    [-1530, 1380],
    [-1870, 1510],
    [-1500, 950],
    [-1910, 770],
    [-1550, 440],
    [-1020, 640],
    [-580, 400],
    [-380, 220],
    [-1010, 20],
    [-420, -290],
    [-870, -640],
    [-1710, -900],
    [-1360, -1480],
    [-830, -1170],
    [-180, -660],
    [330, -410],
    [380, -490],
    [-220, -1340],
    [80, -1740],
    [440, -990],
    [700, -660],
    [820, -1420],
    [1320, -1110],
    [1680, -750],
    [1240, -440],
    [1800, -90],
    [1260, 210],
    [1850, 840],
    [1540, 1100],
    [940, 260],
    [500, -10],
    [530, 790],
]
pts = route(A)
from scipy.ndimage import minimum_filter1d
from build_geneva import water_region

rads = radius(pts)
grid = minimum_filter1d(rads, 76, mode="wrap", origin=-15)
s0 = np.argmin(np.linalg.norm(pts - [390, 900], axis=1) + (grid < 500) * 10000)
pts = np.roll(pts, -s0, axis=0)
water = water_region(d["water"])
wet = pts[shapely.contains_xy(water, *pts.T)]
bridges = [
    shapely.LineString(np.array(x["pts"]).reshape(-1, 2))
    for x in r
    if x["bridge"] and x["width"] >= 5
]
offset = shapely.distance(shapely.union_all(bridges), shapely.points(wet))
print("grid", grid[s0], pts[0], "bridge", len(wet), offset.max(), wet[offset > 4][::8])
out = pathlib.Path("engine/ApexOverflow/assets/models/zurich")
out.mkdir(exist_ok=True, parents=True)
(out / ".gdignore").touch()
np.savetxt(out / "circuit.path", pts, delimiter=",", fmt="%.6f")
line, tree = read_circuit(out / "circuit.path")
print("metres", line.length)
pairs = tree.query_pairs(22, output_type="ndarray")
gap = np.abs(np.diff(pairs).ravel())
assert not np.any(np.minimum(gap, len(pts) - gap) > 40)
assert (
    18000 < line.length < 23000
    and min(radius(pts)) > 19
    and min(np.r_[radius(pts)[-20:], radius(pts)[:51]]) > 500
    and offset.max() < 4.1
)
ex = line.buffer(8.35)
shapely.prepare(ex)
houses = list(polygons(b, 0.045, 8, ex))
assert min(shapely.distance(line, shapely.Polygon(p)) for h, p in houses) > 8.25
banks = water.boundary.difference(line.buffer(9))
lake = [
    (0, np.array(t.exterior.coords)[:3])
    for t in shapely.get_parts(shapely.constrained_delaunay_triangles(water))
]
lake.extend(
    (1, np.array(t.coords))
    for t in shapely.get_parts(banks)
    if t.geom_type == "LineString"
)
roads = [
    (a["width"], np.array(a["pts"]).reshape(-1, 2))
    for a in r
    if a["width"] >= 4 and not a["tunnel"]
]
rails = [
    (-1, np.array(a["pts"]).reshape(-1, 2))
    for a in d["railways"]
    if not a["tunnel"] and a["kind"] == "tram"
]
trees = np.array([(t["x"], t["z"], np.clip(t["h"] or 10, 5, 20)) for t in d["trees"]])
dist = distances_to_route(tree, trees[:, :2])
trees = trees[(dist > 13) & (dist < 110)]
with (out / "district.bin").open("wb") as f:
    f.write(b"ZRH1")
    for group in (houses, lake, roads + rails):
        f.write(struct.pack("<i", len(group)))
        for value, p in group:
            f.write(struct.pack("<fi", value, len(p)))
            f.write(p.astype("<f4").tobytes())
    f.write(struct.pack("<i", len(trees)))
    f.write(trees.astype("<f4").tobytes())
print("houses lake roads tram trees", *map(len, [houses, lake, roads, rails, trees]))
shutil.copyfile(P / "zurich-surroundings.bin", out / "surroundings.bin")
parks = [
    shapely.Polygon(np.array(a["ring"]).reshape(-1, 2)).buffer(0)
    for a in d["parks"]
    if a["kind"]
    in ("park", "grass", "garden", "grassland", "wood", "meadow", "recreation_ground")
]
patch = (
    shapely.union_all(parks)
    .intersection(line.buffer(42))
    .difference(line.buffer(8.5))
    .difference(water)
)
shapely.prepare(patch)
obstacles = [shapely.Polygon(p) for h, p in houses]
obstacles.extend(
    shapely.LineString(np.array(a["pts"]).reshape(-1, 2)).buffer(
        a.get("width", 3) / 2, quad_segs=2
    )
    for a in r + d["railways"]
    if not a["tunnel"] and len(a["pts"]) >= 4
)
lawns = patch.difference(
    shapely.union_all([o for o in obstacles if patch.intersects(o)])
).buffer(-0.65)
points = candidates(lawns)
points = points[cKDTree(trees[:, :2]).query(points)[0] > 0.95]
roots = np.column_stack(
    (points[:, 0], np.full(len(points), 4.76), points[:, 1])
).astype("<f4")
cells = np.floor(points / 24).astype(int)
order = np.lexsort(cells.T)
groups = np.split(
    roots[order], np.flatnonzero(np.any(np.diff(cells[order], axis=0), axis=1)) + 1
)
with (out / "grass.bin").open("wb") as f:
    f.write(struct.pack("<4si", b"GVG1", len(groups)))
    for group in groups:
        f.write(struct.pack("<i", len(group)))
        f.write(group.tobytes())
print("grass", len(points))
from zurich_water import bake

bake(water, out / "water.bin")
from build_geneva_roofs import fit_roofs

fit_roofs(P, out, (2683000, 1247700), b"ZRH1")
