"""Select additional pavement sites using the same survey exclusions as the road audit."""

from check_harbour_refresh import R, idx, s, v, extra
import numpy as np
import shapely as g
from scipy.spatial import cKDTree

with (R / "pavement.bin").open("rb") as f:

    def layer():
        n = int(np.fromfile(f, "<i4", 1)[0])
        return g.polygons(np.fromfile(f, "<f4", 6 * n).reshape(-1, 3, 2))

    layers = [layer() for _ in range(5)]
walk = g.STRtree(np.concatenate(layers))


def table(name):
    return np.loadtxt(R / (name + ".csv"), delimiter=",", ndmin=2)


obstacles = g.STRtree(
    [
        g.LineString(r[:4].reshape(2, 2))
        for key in ["footbridges", "footbridge-stairs", "covered-walks"]
        for r in table(key)
    ]
)
fixed = cKDTree(
    np.vstack(
        [
            table(key)[:, :2]
            for key in ["local-trees", "local-seats", "footbridge-piers"]
        ]
    )
)
front = cKDTree(table("frontage")[:, 2:4])
road = cKDTree(v)
width = table("night-road")[:,1] + extra
spans = np.loadtxt(R / "central-structures.csv", delimiter=",", usecols=(0, 1), encoding="utf8")
sites = []
for i in range(10, len(v) - 10, 5):
    if np.any((s[i] > spans[:, 0] - 40) & (s[i] < spans[:, 1] + 40)):
        continue
    tangent = v[i + 2] - v[i - 2]
    tangent /= np.linalg.norm(tangent)
    right = np.array([-tangent[1], tangent[0]])
    for sign in [-1, 1]:
        for gap in [4.3, 6.2, 8.6, 3.1, 11.8]:
            p = v[i] + sign * right * (width[i] + gap)
            q = g.Point(p)
            if not len(walk.query(q, predicate="intersects")):
                continue
            if (
                len(obstacles.query(q, predicate="dwithin", distance=3.8))
                or fixed.query(p)[0] < 4
            ):
                continue
            d, j = road.query(p)
            margin = d - width[j]
            if margin < 3 or np.any(width[road.query_ball_point(p, 15)] > d - 2):
                continue
            wall = min(idx.geometries[idx.nearest(q)].distance(q), front.query(p)[0])
            tree = margin >= 4 and wall >= 3.5
            if wall < 2.2:
                continue
            if any(
                np.linalg.norm(p - r[:2]) < (16 if tree else 10) for r in sites[-12:]
            ):
                continue
            sites.append([*p, *(-sign * right), int(tree), s[i]])
            break
# Hairpins may bring different stations together.
points = cKDTree(np.array(sites)[:, :2])
kept = []
used = set()
for i, r in enumerate(sites):
    if used.intersection(points.query_ball_point(r[:2], 9)):
        continue
    used.add(i)
    kept.append(r)
print(len(kept), sum(x[4] for x in kept))
np.savetxt(R / "pavement-infill.csv", kept, fmt="%.4f", delimiter=",")
